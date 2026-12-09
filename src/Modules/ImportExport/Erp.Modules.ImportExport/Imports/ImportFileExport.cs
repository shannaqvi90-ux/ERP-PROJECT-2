using System.Runtime.CompilerServices;
using Erp.Kernel.ImportExport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.ImportExport.Imports;

/// <summary>
/// The uploaded import files' part of the full tenant export: unlike the generic table reader (which never writes binary columns),
/// each file's bytes and the error file of its last run are written, as base64 text (critic round 6: the manifest listed
/// <c>importexport.import_files</c> as exported while its bytes were silently left out). Ten files are read at a time
/// (a file is at most 25 MB), in id order, through the module's own context, so the workspace's row-level security applies.
/// </summary>
internal static class ImportFileExport
{
    public const string Table = "importexport.import_files";

    public static ExportRecordType Type { get; } = new(Table, "importexport.export.importFiles",
        ["id", "sessionId", "sizeBytes", "contentBase64", "errorReportBase64", "createdAt", "createdBy", "updatedAt", "updatedBy"], RowsAsync);

    private static async IAsyncEnumerable<ExportRecord> RowsAsync(IServiceProvider services, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<ImportExportDbContext>();
        var last = Guid.Empty;
        while (true)
        {
            var page = await db.ImportFiles.AsNoTracking().Where(f => f.Id.CompareTo(last) > 0).OrderBy(f => f.Id).Take(10).ToListAsync(cancellationToken);
            if (page.Count == 0)
            {
                yield break;
            }
            foreach (var f in page)
            {
                yield return new ExportRecord(f.Id,
                [
                    f.Id, f.SessionId, f.SizeBytes, Convert.ToBase64String(f.Content), f.ErrorReport is null ? null : Convert.ToBase64String(f.ErrorReport),
                    f.CreatedAt, f.CreatedBy, f.UpdatedAt, f.UpdatedBy,
                ]);
            }
            last = page[^1].Id;
        }
    }
}
