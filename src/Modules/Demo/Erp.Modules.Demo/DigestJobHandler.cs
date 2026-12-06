using Erp.Modules.Jobs.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Demo;

/// <summary>Counts the team's notes and keeps the count as the job's result. It exists only to show that a module that
/// is off for a workspace runs no job there (p17).</summary>
internal sealed class DigestJobHandler : IJobHandler
{
    public const string TypeKey = "demo.digest";

    public static readonly JobType Type = new(TypeKey, "job.type.demo.digest", MaxAttempts: 1, Timeout: TimeSpan.FromMinutes(2),
        RunPermission: DemoPermissions.NotesCreate, Description: "job.type.demo.digest.description", Manual: true, Schedulable: true);

    public async Task RunAsync(IJobContext context)
    {
        var db = context.Services.GetRequiredService<DemoDbContext>();
        var count = await db.Notes.AsNoTracking().CountAsync(context.Cancellation);
        context.SetResult(new { notes = count });
    }
}
