using System.IO.Compression;
using System.Text;
using Erp.Kernel.Seeding;
using Erp.Modules.Attachments.Contracts;
using Erp.Modules.ImportExport.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.ImportExport.Seeding;

/// <summary>
/// Gives the demo and the gate workspaces something to show and to try to reach: one finished import of contacts, with an error
/// file. The gate workspaces also get one finished full export holding a small file, kept in the file store like a real one, so the
/// isolation attack has a finished export of tenant B's to aim at; the demo gets none (a seeded "ready" export that holds only a readme
/// would pass for a real one; round 6 critic). Names and texts carry the workspace's mark, so tenant B's canary in an answer to tenant A
/// is recognised. A minimal or newly provisioned workspace has none.
/// </summary>
internal sealed class ImportExportSeeder(ImportExportDbContext db, IServiceProvider services) : ITenantSeeder
{
    public int Order => 200;

    public async Task SeedAsync(TenantSeedContext context, CancellationToken cancellationToken)
    {
        if (context.Plan.Profile is SeedProfile.Minimal or SeedProfile.Provision || await db.ImportSessions.AnyAsync(cancellationToken))
        {
            return;
        }
        var at = new DateTimeOffset(2024, 2, 5, 9, 0, 0, TimeSpan.Zero);
        var fileName = context.Mark("customers-import") + ".csv";
        var csv = $"Name,Email,Phone\r\n{context.Mark("Gulf Spare Parts Trading")},orders@{context.Tenant.EmailDomain},+971 4 555 0100\r\n,,\r\n";
        var report = $"Name,Email,Phone,Row number,Problems (English),Problems (Arabic)\r\n,,,3,nameEn: Enter the name in English or in Arabic.,nameEn: أدخل الاسم بالإنجليزية أو بالعربية.\r\n";
        var session = new ImportSession
        {
            RecordType = "contacts.contacts",
            FileName = fileName,
            Format = "csv",
            Status = ImportStatus.Failed,
            RowCount = 2,
            Headers = "[\"Name\",\"Email\",\"Phone\"]",
            Mapping = "[\"name\",\"email\",\"phone\"]",
            Sources = "nnn",
            Sample = System.Text.Json.JsonSerializer.Serialize(new[] { new[] { context.Mark("Gulf Spare Parts Trading"), $"orders@{context.Tenant.EmailDomain}", "+971 4 555 0100" } }),
            OnError = ImportOnError.Reject,
            RowsChecked = 2,
            RowsValid = 1,
            RowsImported = 0,
            RowsFailed = 1,
            Issues = System.Text.Json.JsonSerializer.Serialize(new[] { new { row = 3, field = "nameEn", code = "required", en = "Enter the name in English or in Arabic.", ar = "أدخل الاسم بالإنجليزية أو بالعربية." } }),
            FinishedAt = at,
        };
        foreach (var (header, field) in new[] { ("customerstreetaddress", "addressLine1"), ("customertrnnumber", "taxRegistrationNumber"), ("customerlicenceno", "tradeLicenceNumber") })
        {
            db.ImportMappings.Add(new ImportMapping { RecordType = "contacts.contacts", HeaderKey = header, FieldKey = field, TimesUsed = 3, LastUsedAt = at });
        }
        db.ImportSessions.Add(session);
        db.ImportFiles.Add(new ImportFile { SessionId = session.Id, SizeBytes = csv.Length, Content = new UTF8Encoding(false).GetBytes(csv), ErrorReport = new UTF8Encoding(true).GetBytes(report) });

        if (context.Plan.Profile == SeedProfile.Gate && services.GetService<IExportFileStore>() is { } store)
        {
            using var buffer = new MemoryStream();
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            {
                using var entry = zip.CreateEntry("README.txt").Open();
                entry.Write(Encoding.UTF8.GetBytes(context.Mark("Export of the gate workspace") + "\r\n"));
            }
            buffer.Position = 0;
            var blob = await store.SaveAsync(context.Tenant.Id, buffer, buffer.Length, cancellationToken);
            var export = new TenantExport
            {
                Status = ExportStatus.Succeeded,
                Format = "csv",
                FileCount = 1,
                ByteSize = blob.Size,
                RecordCounts = "{\"contacts.contacts\":0}",
                FinishedAt = at,
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(3650),
            };
            db.TenantExports.Add(export);
            db.ExportFiles.Add(new ExportFile { ExportId = export.Id, SizeBytes = blob.Size, StorageKey = blob.Key, Sha256 = blob.Sha256 });
        }
        await db.SaveChangesAsync(cancellationToken);
    }
}
