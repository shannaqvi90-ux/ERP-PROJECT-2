using Erp.Kernel.Seeding;
using Erp.Modules.Platform.Plans;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Seeding;

/// <summary>
/// Gives every workspace its plan record (any profile; idempotent). A provisioned workspace and the
/// minimal profile start on the starter plan (no business module). The demo: the first workspace has
/// every module (the full plan), the second none; the gate pair: workspace A has every module,
/// workspace B none, so the gates can attack from a workspace that has a module toward one that does
/// not and the other way round.
/// </summary>
internal sealed class PlatformSeeder(PlatformDbContext db, PlanCatalog plans) : ITenantSeeder
{
    public int Order => 40;

    public async Task SeedAsync(TenantSeedContext context, CancellationToken cancellationToken)
    {
        if (await db.Plans.AnyAsync(cancellationToken))
        {
            return;
        }
        var key = context.Plan.Profile switch
        {
            SeedProfile.Demo => context.Plan.Tenants[0].Id == context.Tenant.Id ? PlanCatalog.Full : PlanCatalog.Starter,
            SeedProfile.Gate => context.Plan.Tenants[0].Id == context.Tenant.Id ? PlanCatalog.Full : PlanCatalog.Starter,
            _ => PlanCatalog.Starter,
        };
        var plan = plans.Find(key)!;
        db.Plans.Add(new TenantPlan { PlanKey = plan.Key, Modules = [.. plan.Modules], MaxUsers = plan.MaxUsers, MaxStorageBytes = plan.MaxStorageBytes });
        await db.SaveChangesAsync(cancellationToken);
    }
}
