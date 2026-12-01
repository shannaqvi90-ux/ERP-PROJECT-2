using Erp.Kernel.Seeding;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Demo.Seeding;

/// <summary>A few notes for every workspace, whether it has the module on or not: switching a module off never deletes data,
/// so the notes are there when it is turned on. The gate workspaces' notes carry the workspace's canary where it has one.</summary>
internal sealed class DemoSeeder(DemoDbContext db) : ITenantSeeder
{
    public int Order => 300;

    public async Task SeedAsync(TenantSeedContext context, CancellationToken cancellationToken)
    {
        if (context.Plan.Profile == SeedProfile.Minimal || await db.Notes.AnyAsync(cancellationToken))
        {
            return;
        }
        var marker = context.Tenant.Canary ?? context.Tenant.NameEn;
        db.Notes.AddRange(
            new Note { Title = $"Welcome to {marker}", Body = "Team notes are shared by everyone in the workspace." },
            new Note { Title = "Month-end", Body = "Delivery notes are checked on the last working day." },
            new Note { Title = "Training", Body = "Arabic and English screens can be switched at any time." });
        await db.SaveChangesAsync(cancellationToken);
    }
}
