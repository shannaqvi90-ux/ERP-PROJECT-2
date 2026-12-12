using Erp.Kernel.Data;
using Erp.Kernel.Localization;
using Erp.Modules.Jobs.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.ImportExport.Exports;

/// <summary>
/// Removes the zips of the workspace's full exports once they are past their lifetime (the export's record stays, as expired), and the
/// oldest records beyond those kept. Every finished export queues one of these jobs for the moment it expires, so a zip holding the whole
/// workspace never stays in the file store because nobody started another export (r8 critic).
/// </summary>
internal sealed class ForgetExportsJobHandler : IJobHandler
{
    public const string TypeKey = "importexport.forgetExports";

    /// <summary>How long after an export's expiry its removal runs (the expiry is checked against the clock, so it must have passed).</summary>
    public static readonly TimeSpan After = TimeSpan.FromMinutes(1);

    public static readonly JobType Type = new(TypeKey, "job.type.importexport.forgetExports", MaxAttempts: 3, Timeout: TimeSpan.FromMinutes(10),
        RunPermission: null, Description: "job.type.importexport.forgetExports.description");

    /// <summary>The job that removes an export's zip when it expires, queued in the caller's unit of work (it is kept only if that is).</summary>
    public static Task<JobTicket> QueueAsync(IServiceProvider services, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var strings = services.GetRequiredService<StringCatalog>();
        return services.GetRequiredService<IJobQueue>().EnqueueAsync(new JobRequest(TypeKey, null,
            new JobText(strings.Get("job.title.importexport.forgetExports", "en"), strings.Get("job.title.importexport.forgetExports", "ar")),
            RunAt: expiresAt + After, Source: JobSource.Module), cancellationToken);
    }

    public async Task RunAsync(IJobContext context)
    {
        var services = context.Services;
        var db = services.GetRequiredService<ImportExportDbContext>();
        var tenant = services.GetRequiredService<ITenantContext>();
        await TenantExports.ForgetAsync(db, services, tenant.TenantId, context.Cancellation);
        await db.SaveChangesAsync(context.Cancellation);
        context.SetResult(new { removed = true });
    }
}
