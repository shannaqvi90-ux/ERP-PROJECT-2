using System.Runtime.CompilerServices;
using Erp.Kernel.Data;
using Erp.Kernel.ImportExport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Audit;

/// <summary>
/// The audit trail's part of the full tenant export (p14): every row of <c>audit.entries</c> of the workspace, oldest first, in pages
/// by id (a workspace holds hundreds of thousands), one row per change with its field-by-field changes as JSON text. The export
/// stops at the newest row that existed when it started, so the changes the export itself causes never make it chase its own tail.
/// </summary>
public static class AuditExport
{
    public const string Table = "audit.entries";
    private const int Page = 5000;

    public static ExportRecordType Type { get; } = new(Table, "audit.export.entries",
    [
        "id", "occurredAt", "actorId", "actorKind", "recordType", "recordId", "action", "recordLabel", "recordLabelAr", "recordCode",
        "recordCompanyId", "recordBranchId", "transactionId", "correlationId", "changes",
    ], RowsAsync);

    private static async IAsyncEnumerable<ExportRecord> RowsAsync(IServiceProvider services, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<KernelDbContext>();
        var newest = await db.AuditEntries.AsNoTracking().MaxAsync(e => (long?)e.Id, cancellationToken);
        if (newest is null)
        {
            yield break;
        }
        var last = 0L;
        while (true)
        {
            var from = last;
            var page = await db.AuditEntries.AsNoTracking().Where(e => e.Id > from && e.Id <= newest).OrderBy(e => e.Id).Take(Page).ToListAsync(cancellationToken);
            if (page.Count == 0)
            {
                yield break;
            }
            foreach (var e in page)
            {
                var changes = e.Changes.RootElement.GetRawText();
                e.Changes.Dispose();
                yield return new ExportRecord(e.Uid,
                [
                    e.Id, e.OccurredAt, e.ActorId, e.ActorKind, e.RecordType, e.RecordId, e.Action, e.RecordLabel, e.RecordLabelAr, e.RecordCode,
                    e.RecordCompanyId, e.RecordBranchId, e.TransactionId, e.CorrelationId, changes,
                ]);
            }
            last = page[^1].Id;
        }
    }
}
