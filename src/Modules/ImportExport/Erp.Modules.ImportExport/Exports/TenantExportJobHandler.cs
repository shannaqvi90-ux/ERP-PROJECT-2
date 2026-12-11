using System.Globalization;
using System.IO.Compression;
using System.IO.Pipelines;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Erp.Kernel.CustomFields;
using Erp.Kernel.Data;
using Erp.Kernel.ImportExport;
using Erp.Kernel.Localization;
using Erp.Kernel.Modules;
using Erp.Modules.Attachments.Contracts;
using Erp.Modules.ImportExport.Contracts;
using Erp.Modules.ImportExport.Imports;
using Erp.Modules.Jobs.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Modules.ImportExport.Exports;

/// <summary>
/// Writes the full export of a workspace (p14, owner decision of 2026-11-12, needs-human #44): a zip file with a manifest
/// (<c>manifest.json</c>: what the files hold, their columns, counts and checksums), a readme in English and Arabic, one CSV or JSON
/// file per kind of record every module registered (<c>data/&lt;schema.table&gt;.csv</c>, the record's custom fields as extra columns) and the
/// workspace's attachments (<c>attachments/</c> with their index <c>data/attachments.csv</c>). The job runs in the workspace's
/// own unit of work, so it reads only that workspace's rows; the zip streams into the workspace's file store (no copy in memory or in the
/// database, no size cap) and is kept for a few days.
/// </summary>
internal sealed class TenantExportJobHandler : IJobHandler
{
    public const string TypeKey = "importexport.tenantExport";
    private const int Chunk = 500;

    public static readonly JobType Type = new(TypeKey, "job.type.importexport.tenantExport", MaxAttempts: 1, Timeout: TimeSpan.FromHours(4),
        RunPermission: null, Description: "job.type.importexport.tenantExport.description");

    public async Task RunAsync(IJobContext context)
    {
        var services = context.Services;
        var db = services.GetRequiredService<ImportExportDbContext>();
        var strings = services.GetRequiredService<StringCatalog>();
        if (context.Payload.ValueKind != JsonValueKind.Object || !context.Payload.TryGetProperty("exportId", out var idElement) || !idElement.TryGetGuid(out var exportId))
        {
            throw new JobFailure("importexport.export.payload", new JobText("The job has no export to write.", "ليس للمهمة تصدير لكتابته."), retry: false);
        }
        var export = await db.TenantExports.SingleOrDefaultAsync(e => e.Id == exportId, context.Cancellation);
        if (export is null)
        {
            throw new JobFailure("importexport.export.gone", new JobText("The export was removed before it was written.", "تمت إزالة التصدير قبل كتابته."), retry: false);
        }
        var tenant = services.GetRequiredService<ITenantContext>();
        IExportFileStore? store = null;
        ExportSummary summary;
        StoredBlob blob;
        // The zip is streamed, entry by entry, into the workspace's file store through a small pipe: nothing of it is held in memory
        // or in the database, so its size is bounded only by the storage (round 6's 256 MB cap, from building it in memory, is gone).
        var written = new CountingProgress();
        try
        {
            // The store is made on first use (it makes its folder then), so a store that cannot be reached fails here, visibly.
            store = services.GetService<IExportFileStore>() ?? throw new IOException("No file store is registered.");
            (summary, blob) = await StreamToStoreAsync(store, tenant.TenantId, (output, token) => WriteZipAsync(services, export.Format, output,
                (percent, text) => context.ReportAsync(percent, text), token, written), context.Cancellation);
        }
        catch (OperationCanceledException)
        {
            // Stopped by the administrator or the worker: the export ends visibly as failed, so a new one can be started.
            await FailAsync(db, export, strings, "exportStopped", CancellationToken.None);
            return;
        }
        catch (Exception e) when (e is not JobFailure)
        {
            // Whatever went wrong (storage full or not reachable, a record that cannot be written): the export must not stay "queued" for ever.
            var code = IsDiskFull(e) ? "exportNoSpace" : e is UnauthorizedAccessException or IOException ? "exportStorage" : "exportFailed";
            services.GetService<ILoggerFactory>()?.CreateLogger<TenantExportJobHandler>()
                .LogError(e, "The full export {ExportId} failed ({Code}).", export.Id, code);
            await FailAsync(db, export, strings, code, CancellationToken.None, Math.Max(1, written.Bytes / (1024 * 1024)));
            return;
        }
        try
        {
            db.ExportFiles.Add(new ExportFile { ExportId = export.Id, SizeBytes = blob.Size, StorageKey = blob.Key, Sha256 = blob.Sha256 });
            export.Status = ExportStatus.Succeeded;
            export.FileCount = summary.FileCount;
            export.ByteSize = blob.Size;
            export.RecordCounts = JsonSerializer.Serialize(summary.Counts, JsonSerializerOptions.Web);
            export.FinishedAt = DateTimeOffset.UtcNow;
            export.ExpiresAt = export.FinishedAt + TenantExports.Lifetime;
            // The zip leaves the store when it expires, whether or not anyone starts another export.
            await ForgetExportsJobHandler.QueueAsync(services, export.ExpiresAt.Value, context.Cancellation);
            await db.SaveChangesAsync(context.Cancellation);
        }
        catch
        {
            // The record of the file was not kept: the file must not stay behind in the store.
            await store.DeleteAsync(tenant.TenantId, blob.Key, CancellationToken.None);
            throw;
        }
        context.SetResult(new { files = export.FileCount, bytes = export.ByteSize, records = summary.Counts });
        await context.ReportAsync(100, new JobText($"Wrote {export.FileCount} files.", $"تمت كتابة {export.FileCount} ملفًا."));
    }

    /// <summary>
    /// Runs <paramref name="write"/> into a pipe whose other end the store reads into a new file of the workspace. A failure on either
    /// side stops the other: the store's own error (no room, no folder) is the one raised when the store failed first, and a write
    /// that failed leaves no file behind (the store removes a file it did not finish).
    /// </summary>
    internal static async Task<(T Result, StoredBlob Blob)> StreamToStoreAsync<T>(IExportFileStore store, Guid tenantId, Func<Stream, CancellationToken, Task<T>> write, CancellationToken cancellationToken)
    {
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 4 * 1024 * 1024, resumeWriterThreshold: 2 * 1024 * 1024, useSynchronizationContext: false));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var save = Task.Run(async () =>
        {
            try
            {
                await using var reader = pipe.Reader.AsStream();
                return await store.SaveAsync(tenantId, reader, long.MaxValue - 1, stop.Token);
            }
            catch (Exception e)
            {
                await pipe.Reader.CompleteAsync(e);
                await stop.CancelAsync();
                throw;
            }
        }, CancellationToken.None);
        T result;
        try
        {
            await using (var output = pipe.Writer.AsStream())
            {
                result = await write(output, stop.Token);
            }
        }
        catch (Exception e)
        {
            await pipe.Writer.CompleteAsync(e);
            Exception? stored = null;
            try
            {
                await save;
            }
            catch (Exception failure)
            {
                stored = failure;
            }
            if (stored is not null and not OperationCanceledException && !cancellationToken.IsCancellationRequested && !ReferenceEquals(stored, e))
            {
                // The store failed first (and stopped the writer): its error says what went wrong.
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(stored);
            }
            // Otherwise the write's own error is the one to raise; the store has removed its unfinished file.
            throw;
        }
        var blob = await save;
        return (result, blob);
    }

    private static bool IsDiskFull(Exception e)
    {
        for (var current = e; current is not null; current = current.InnerException)
        {
            // ENOSPC (28) on Linux, ERROR_DISK_FULL (112) and ERROR_HANDLE_DISK_FULL (39) on Windows.
            if (current is IOException io && (io.HResult & 0xFFFF) is 28 or 39 or 112)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>What a written export holds.</summary>
    internal sealed record ExportSummary(int FileCount, SortedDictionary<string, long> Counts, long AttachmentCount, long AttachmentBytes);

    /// <summary>Bytes of attachments written so far (for the progress line and a failure's message).</summary>
    internal sealed class CountingProgress
    {
        public long Bytes;
    }

    /// <summary>
    /// Writes the whole export of the current workspace as a zip to <paramref name="output"/> (which need not be seekable), entry by
    /// entry: nothing but one page of records and one attachment's copy buffer is held at a time. Reads through
    /// <paramref name="services"/>, whose unit of work is bound to the workspace. Used by the job, and by the isolation probe on a
    /// stream of its own.
    /// </summary>
    internal static async Task<ExportSummary> WriteZipAsync(IServiceProvider services, string format, Stream output, Func<int, JobText, Task> report,
        CancellationToken cancellationToken, CountingProgress? written = null)
    {
        written ??= new CountingProgress();
        var catalog = services.GetRequiredService<ModuleCatalog>();
        var strings = services.GetRequiredService<StringCatalog>();
        var json = format == "json";
        var types = catalog.ExportRecordTypes.OrderBy(t => t.Table, StringComparer.Ordinal).ToList();
        var attachments = services.GetService<IAttachmentExport>();
        var customFields = services.GetService<ICustomFields>();
        var counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        var manifestFiles = new List<object>();
        long attachmentCount = 0;
        long attachmentBytes = 0;
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var step = 0;
            // Records take the first half of the bar, attachments (usually most of the bytes) the second.
            var steps = types.Count;
            foreach (var type in types)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // The line names the kind of record in the reader's language (the manifest's labels), never its table code.
                await report(step * 50 / Math.Max(1, steps), new JobText($"Writing {strings.Get(type.LabelKey, "en")} ({step + 1} of {steps}).", $"كتابة {strings.Get(type.LabelKey, "ar")} ({step + 1} من {steps})."));
                var custom = type.CustomFieldRecord is null || customFields is null ? [] : await customFields.FieldsAsync(type.CustomFieldRecord, cancellationToken);
                var columns = type.Columns.Concat(custom.Select(c => ImportCustomValues.Prefix + c.Key)).ToList();
                var path = $"data/{type.Table}.{format}";
                var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
                long records;
                string sha;
                await using (var stream = entry.Open())
                await using (var hashed = new HashingStream(stream))
                {
                    records = await WriteRecordsAsync(type, columns, custom, customFields, services, json, hashed, cancellationToken);
                    sha = hashed.Hex();
                }
                counts[type.Table] = records;
                manifestFiles.Add(new { path, recordType = type.Table, label = new { en = strings.Get(type.LabelKey, "en"), ar = strings.Get(type.LabelKey, "ar") }, records, columns, sha256 = sha });
                step++;
            }
            if (attachments is not null)
            {
                var total = await attachments.ListAsync(null, 1, cancellationToken) is { Count: > 0 } ? await CountAsync(attachments, cancellationToken) : (Files: 0L, Bytes: 0L);
                await report(50, new JobText($"Writing {total.Files} attachments.", $"كتابة {total.Files} مرفقًا."));
                var index = new List<ExportedFile>();
                Guid? after = null;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var page = await attachments.ListAsync(after, Chunk, cancellationToken);
                    if (page.Count == 0)
                    {
                        break;
                    }
                    foreach (var file in page)
                    {
                        await using var source = await attachments.OpenAsync(file.Id, cancellationToken);
                        if (source is null)
                        {
                            continue;
                        }
                        var entry = zip.CreateEntry(AttachmentPath(file), CompressionLevel.NoCompression);
                        await using (var target = entry.Open())
                        {
                            await source.CopyToAsync(target, cancellationToken);
                        }
                        index.Add(file);
                        attachmentCount++;
                        attachmentBytes += file.SizeBytes;
                        written.Bytes = attachmentBytes;
                        var percent = total.Bytes > 0 ? 50 + (int)(attachmentBytes * 48 / total.Bytes) : 50 + (int)(attachmentCount * 48 / Math.Max(1, total.Files));
                        await report(Math.Min(98, percent), new JobText($"Writing attachments: {attachmentCount} of {total.Files} ({attachmentBytes / (1024 * 1024)} of {total.Bytes / (1024 * 1024)} MB).",
                            $"كتابة المرفقات: {attachmentCount} من {total.Files} ({attachmentBytes / (1024 * 1024)} من {total.Bytes / (1024 * 1024)} ميغابايت)."));
                    }
                    after = page[^1].Id;
                }
                string[] attachmentColumns = ["id", "recordType", "recordId", "name", "contentType", "sizeBytes", "sha256", "createdAt", "path"];
                var indexPath = $"data/attachments.{format}";
                var indexEntry = zip.CreateEntry(indexPath, CompressionLevel.Optimal);
                string indexSha;
                await using (var stream = indexEntry.Open())
                await using (var hashed = new HashingStream(stream))
                {
                    var rows = index.Select(f => new ExportRecord(f.Id, [f.Id, f.RecordType, f.RecordId, f.Name, f.ContentType, f.SizeBytes, f.Sha256, f.CreatedAt, AttachmentPath(f)]));
                    await WriteAsync(attachmentColumns, rows.ToAsyncEnumerable(), json, hashed, cancellationToken);
                    indexSha = hashed.Hex();
                }
                counts["attachments.files"] = index.Count;
                manifestFiles.Add(new { path = indexPath, recordType = "attachments.files", label = new { en = "Attachments", ar = "المرفقات" }, records = (long)index.Count, columns = attachmentColumns, sha256 = indexSha });
            }
            await report(99, new JobText("Writing the manifest.", "كتابة ملف البيان."));
            var manifest = new
            {
                format = "erp-tenant-export",
                version = 1,
                generatedAt = DateTimeOffset.UtcNow,
                recordFormat = format,
                files = manifestFiles,
                attachments = new { count = attachmentCount, bytes = attachmentBytes, folder = "attachments/" },
                notes = new
                {
                    en = "Every file is UTF-8. CSV: comma separated, a header row, quotes around text with commas or line breaks, dates as ISO 8601, amounts as plain decimals with their currency in the neighbouring columns. JSON: an array of objects keyed by the column names.",
                    ar = "كل الملفات بترميز UTF-8. ملفات CSV: مفصولة بفواصل مع صف رؤوس، والنص الذي يحوي فواصل أو أسطرًا جديدة بين علامتي اقتباس، والتواريخ بصيغة ISO 8601، والمبالغ أعداد عشرية عادية وعملتها في الأعمدة المجاورة. ملفات JSON: مصفوفة كائنات مفاتيحها أسماء الأعمدة.",
                },
            };
            await WriteTextAsync(zip, "manifest.json", JsonSerializer.Serialize(manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }), cancellationToken);
            await WriteTextAsync(zip, "README.txt", Readme(format), cancellationToken);
        }
        await output.FlushAsync(cancellationToken);
        return new ExportSummary(manifestFiles.Count + 2 + (int)attachmentCount, counts, attachmentCount, attachmentBytes);
    }

    private static string AttachmentPath(ExportedFile file) => $"attachments/{file.Id:N}-{ImportEngine.CleanFileName(file.Name).Replace('/', '_')}";

    private static async Task<(long Files, long Bytes)> CountAsync(IAttachmentExport attachments, CancellationToken cancellationToken)
    {
        long files = 0;
        long bytes = 0;
        Guid? after = null;
        while (await attachments.ListAsync(after, 1000, cancellationToken) is { Count: > 0 } page)
        {
            files += page.Count;
            bytes += page.Sum(f => f.SizeBytes);
            after = page[^1].Id;
        }
        return (files, bytes);
    }

    private static async Task FailAsync(ImportExportDbContext db, TenantExport export, StringCatalog strings, string code, CancellationToken cancellationToken, params object[] args)
    {
        export.Status = ExportStatus.Failed;
        export.FailureCode = code;
        export.FailureEn = strings.Get("problem." + code, "en", args);
        export.FailureAr = strings.Get("problem." + code, "ar", args);
        export.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task WriteTextAsync(ZipArchive zip, string path, string text, CancellationToken cancellationToken)
    {
        await using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text), cancellationToken);
    }

    private static string Readme(string format) =>
        "FULL EXPORT OF THE WORKSPACE\r\n============================\r\n" +
        "manifest.json lists every file with its columns, record count and SHA-256 checksum.\r\n" +
        $"data/ holds one {format.ToUpperInvariant()} file per kind of record (named schema.table); the workspace's custom fields are the columns that start with custom.\r\n" +
        "attachments/ holds the attached files; data/attachments." + format + " says which record each belongs to.\r\n" +
        "data/audit.entries holds the audit trail: who changed what, and when, field by field (the changes column is JSON). data/numbering.counters and data/numbering.issued_numbers hold the document number counters and every number issued.\r\n" +
        "data/importexport.import_files holds each uploaded import file and the error file of its last run as base64 text (columns contentBase64 and errorReportBase64).\r\n" +
        "Left out on purpose: password hashes, sign-in sessions, passkeys and sign-in attempt counters (secrets), and copies of earlier exports.\r\n" +
        "All text is UTF-8. Dates are ISO 8601. Amounts are plain decimals; their currency, exchange rate and base-currency amount are in neighbouring columns.\r\n\r\n" +
        "تصدير كامل لمساحة العمل\r\n======================\r\n" +
        "يسرد manifest.json كل ملف مع أعمدته وعدد سجلاته ورمز SHA-256.\r\n" +
        $"يحوي المجلد data ملف {format.ToUpperInvariant()} واحدًا لكل نوع من السجلات (باسم schema.table)، والحقول المخصصة هي الأعمدة التي تبدأ بـ custom.\r\n" +
        "يحوي المجلد attachments الملفات المرفقة، ويبيّن data/attachments." + format + " السجل الذي يخص كل ملف.\r\n" +
        "يحوي data/audit.entries سجل التدقيق: من غيّر ماذا ومتى حقلًا بحقل (عمود changes بصيغة JSON). ويحوي data/numbering.counters عدادات الترقيم وdata/numbering.issued_numbers كل رقم صدر.\r\n" +
        "يحوي data/importexport.import_files كل ملف استيراد مرفوع وملف أخطاء آخر تشغيل له نصًا بترميز base64 (العمودان contentBase64 وerrorReportBase64).\r\n" +
        "مستبعد عمدًا: تجزئات كلمات المرور وجلسات الدخول ومفاتيح المرور وعدادات محاولات الدخول (أسرار)، ونسخ التصديرات السابقة.\r\n" +
        "كل النصوص بترميز UTF-8 والتواريخ بصيغة ISO 8601 والمبالغ أعداد عشرية عادية وعملتها وسعر الصرف والمبلغ بالعملة الأساسية في الأعمدة المجاورة.\r\n";

    private static async Task<long> WriteRecordsAsync(ExportRecordType type, IReadOnlyList<string> columns, IReadOnlyList<CustomFieldInfo> custom, ICustomFields? customFields,
        IServiceProvider services, bool json, Stream output, CancellationToken cancellationToken)
    {
        long count = 0;
        async IAsyncEnumerable<ExportRecord> Rows([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
        {
            var chunk = new List<ExportRecord>(Chunk);
            async IAsyncEnumerable<ExportRecord> Flush()
            {
                var values = custom.Count > 0 && customFields is not null && type.CustomFieldRecord is not null
                    ? await customFields.ValuesAsync(type.CustomFieldRecord, chunk.Select(r => r.Id).ToList(), token)
                    : null;
                foreach (var record in chunk)
                {
                    IDictionary<string, object?>? own = null;
                    values?.TryGetValue(record.Id, out own);
                    yield return custom.Count == 0 ? record : new ExportRecord(record.Id, [.. record.Cells, .. custom.Select(c => own is not null && own.TryGetValue(c.Key, out var v) ? v : null)]);
                }
                chunk.Clear();
            }
            await foreach (var record in type.Rows(services, token))
            {
                chunk.Add(record);
                if (chunk.Count >= Chunk)
                {
                    await foreach (var r in Flush())
                    {
                        yield return r;
                    }
                }
            }
            await foreach (var r in Flush())
            {
                yield return r;
            }
        }
        async IAsyncEnumerable<ExportRecord> Counted(IAsyncEnumerable<ExportRecord> source)
        {
            await foreach (var record in source)
            {
                count++;
                yield return record;
            }
        }
        await WriteAsync(columns, Counted(Rows(cancellationToken)), json, output, cancellationToken);
        return count;
    }

    internal static async Task WriteAsync(IReadOnlyList<string> columns, IAsyncEnumerable<ExportRecord> rows, bool json, Stream output, CancellationToken cancellationToken)
    {
        if (json)
        {
            await using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = false });
            writer.WriteStartArray();
            await foreach (var row in rows.WithCancellation(cancellationToken))
            {
                writer.WriteStartObject();
                for (var i = 0; i < columns.Count && i < row.Cells.Count; i++)
                {
                    writer.WritePropertyName(columns[i]);
                    WriteJsonValue(writer, row.Cells[i]);
                }
                writer.WriteEndObject();
                if (writer.BytesPending > 64 * 1024)
                {
                    await writer.FlushAsync(cancellationToken);
                }
            }
            writer.WriteEndArray();
            await writer.FlushAsync(cancellationToken);
            return;
        }
        var text = new StreamWriter(output, new UTF8Encoding(true), 64 * 1024, leaveOpen: true) { NewLine = "\r\n" };
        await text.WriteLineAsync(string.Join(",", columns.Select(c => ImportEngine.Quote(c))));
        await foreach (var row in rows.WithCancellation(cancellationToken))
        {
            await text.WriteLineAsync(string.Join(",", row.Cells.Select(c => ImportEngine.Quote(CsvText(c)))));
        }
        await text.FlushAsync(cancellationToken);
    }

    private static string? CsvText(object? value) => value switch
    {
        null => null,
        string s => s,
        bool b => b ? "true" : "false",
        DateTimeOffset d => d.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture),
        DateTime d => d.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        JsonElement e => e.ValueKind == JsonValueKind.String ? e.GetString() : e.GetRawText(),
        _ => value.ToString(),
    };

    private static void WriteJsonValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null: writer.WriteNullValue(); break;
            case string s: writer.WriteStringValue(s); break;
            case bool b: writer.WriteBooleanValue(b); break;
            case decimal d: writer.WriteNumberValue(d); break;
            case int i: writer.WriteNumberValue(i); break;
            case long l: writer.WriteNumberValue(l); break;
            case DateTimeOffset d: writer.WriteStringValue(d.ToUniversalTime()); break;
            case Guid g: writer.WriteStringValue(g); break;
            case JsonElement e: e.WriteTo(writer); break;
            default: writer.WriteStringValue(CsvText(value)); break;
        }
    }
}

/// <summary>Passes bytes through and keeps their SHA-256 (for the manifest).</summary>
internal sealed class HashingStream(Stream inner) : Stream
{
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    private string? _hex;

    public string Hex() => _hex ??= Convert.ToHexStringLower(_hash.GetHashAndReset());

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        _hash.AppendData(buffer, offset, count);
        inner.Write(buffer, offset, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        _hash.AppendData(buffer);
        inner.Write(buffer);
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        _hash.AppendData(buffer.Span);
        await inner.WriteAsync(buffer, cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hash.Dispose();
        }
        base.Dispose(disposing);
    }
}
