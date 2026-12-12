using Erp.Kernel.Data;
using Erp.Modules.Attachments.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Erp.Modules.ImportExport.Contracts;
using Erp.Modules.Jobs.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.ImportExport.Exports;

/// <summary>Starts a full export of the current workspace (see <see cref="ITenantExports"/>).</summary>
internal sealed class TenantExports(ImportExportDbContext db, IJobQueue jobs, Erp.Kernel.Localization.StringCatalog strings, ITenantContext tenant, IServiceProvider services) : ITenantExports
{
    /// <summary>How long a finished export can be downloaded.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>An export still queued or running after this long is given up (the job's own limit is 4 hours).</summary>
    public static readonly TimeSpan StalledAfter = TimeSpan.FromHours(5);

    /// <summary>How many exports are kept, newest first (older ones go with their files).</summary>
    public const int Kept = 20;

    public async Task<TenantExportTicket> StartAsync(string format, CancellationToken cancellationToken)
    {
        if (format is not ("csv" or "json"))
        {
            throw new ArgumentException("The format is csv or json.", nameof(format));
        }
        await ForgetAsync(db, services, tenant.TenantId, cancellationToken);
        // An export whose job died without telling it (the worker lost, the job timed out) ends as failed, so it never blocks a new one.
        var giveUp = DateTimeOffset.UtcNow - StalledAfter;
        foreach (var stalled in await db.TenantExports.Where(e => (e.Status == ExportStatus.Queued || e.Status == ExportStatus.Running) && e.CreatedAt < giveUp).ToListAsync(cancellationToken))
        {
            stalled.Status = ExportStatus.Failed;
            stalled.FailureCode = "exportStalled";
            stalled.FailureEn = strings.Get("problem.exportStalled", "en");
            stalled.FailureAr = strings.Get("problem.exportStalled", "ar");
            stalled.FinishedAt = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync(cancellationToken);
        // One export is written at a time: asking again while one is queued or running answers that one (starting twice is not an error).
        var active = await db.TenantExports.AsNoTracking().Where(e => e.Status == ExportStatus.Queued || e.Status == ExportStatus.Running)
            .OrderBy(e => e.CreatedAt).Select(e => new TenantExportTicket(e.Id, e.Status)).FirstOrDefaultAsync(cancellationToken);
        if (active is not null)
        {
            return active;
        }
        var export = new TenantExport { Format = format };
        db.TenantExports.Add(export);
        var ticket = await jobs.EnqueueAsync(new JobRequest(TenantExportJobHandler.TypeKey, new { exportId = export.Id },
            new JobText(strings.Get("job.title.importexport.tenantExport", "en"), strings.Get("job.title.importexport.tenantExport", "ar")), Source: JobSource.Module), cancellationToken);
        export.JobId = ticket.Id;
        await db.SaveChangesAsync(cancellationToken);
        return new TenantExportTicket(export.Id, export.Status);
    }

    /// <summary>The largest full export <see cref="WriteAsync"/> writes at once (the operator console holds it in memory to hand it over).</summary>
    public const long MaxDirectWriteBytes = 256L * 1024 * 1024;

    public async Task<TenantExportSummary> WriteAsync(string format, Stream output, CancellationToken cancellationToken)
    {
        if (format is not ("csv" or "json"))
        {
            throw new ArgumentException("The format is csv or json.", nameof(format));
        }
        // The same streaming writer as the job (p14 round 8), straight into the caller's stream, counted and capped.
        await using var limited = new CappedStream(output, MaxDirectWriteBytes);
        var summary = await TenantExportJobHandler.WriteZipAsync(services, format, limited, (_, _) => Task.CompletedTask, cancellationToken);
        return new TenantExportSummary(summary.Counts, summary.FileCount, limited.Written);
    }

    /// <summary>Removes the files of exports past their lifetime (the record stays, as expired) and the oldest records beyond those kept,
    /// with their zips in the file store.</summary>
    internal static async Task ForgetAsync(ImportExportDbContext db, IServiceProvider services, Guid tenantId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var expired = await db.TenantExports.Where(e => e.Status == ExportStatus.Succeeded && e.ExpiresAt != null && e.ExpiresAt < now).ToListAsync(cancellationToken);
        foreach (var export in expired)
        {
            export.Status = ExportStatus.Expired;
        }
        var old = await db.TenantExports.Where(e => e.Status != ExportStatus.Queued && e.Status != ExportStatus.Running)
            .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id).Skip(Kept - 1).ToListAsync(cancellationToken);
        var gone = expired.Select(e => e.Id).Concat(old.Select(e => e.Id)).Distinct().ToList();
        var files = await db.ExportFiles.Where(f => gone.Contains(f.ExportId)).ToListAsync(cancellationToken);
        foreach (var key in files.Select(f => f.StorageKey).OfType<string>())
        {
            try
            {
                if (services.GetService<IExportFileStore>() is { } store)
                {
                    await store.DeleteAsync(tenantId, key, cancellationToken);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A zip the store cannot remove now does not stop a new export; its record goes, and the store's folder is the operator's.
                services.GetService<Microsoft.Extensions.Logging.ILoggerFactory>()?.CreateLogger<TenantExports>()
                    .LogWarning(e, "The zip {Key} of an expired export could not be removed from the file store.", key);
            }
        }
        db.ExportFiles.RemoveRange(files);
        db.TenantExports.RemoveRange(old);
    }
}

/// <summary>Passes bytes through to a stream it does not own, and refuses (<see cref="InvalidOperationException"/>) past a limit.</summary>
internal sealed class CappedStream(Stream inner, long limit) : Stream
{
    public long Written { get; private set; }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => Written; set => throw new NotSupportedException(); }
    public override void Flush() => inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        Count(count);
        inner.Write(buffer, offset, count);
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Count(buffer.Length);
        await inner.WriteAsync(buffer, cancellationToken);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    private void Count(int count)
    {
        Written += count;
        if (Written > limit)
        {
            throw new InvalidOperationException($"The full export is larger than {limit / (1024 * 1024)} MB.");
        }
    }
}
