using Erp.Kernel.Seeding;
using Erp.Modules.Platform.Plans;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Erp.Modules.Platform.Seeding;

/// <summary>
/// Gives every workspace its plan record (any profile; idempotent). A provisioned workspace and the
/// minimal profile start on the starter plan (no business module). The demo: the first workspace has
/// every module (the full plan), the second none; the gate pair: workspace A has every module,
/// workspace B too unless a test asks otherwise, so the gates can attack from a workspace that has a module toward one that does
/// not and the other way round.
/// </summary>
internal sealed class PlatformSeeder(PlatformDbContext db, PlanCatalog plans, IConfiguration configuration) : ITenantSeeder
{
    public int Order => 40;

    public async Task SeedAsync(TenantSeedContext context, CancellationToken cancellationToken)
    {
        if (await db.Plans.AnyAsync(cancellationToken))
        {
            return;
        }
        var first = context.Plan.Tenants[0].Id == context.Tenant.Id;
        // The gate pair: both workspaces have every module, so the gates can write as either one into every module (a module that
        // is off answers 404 and no write of that workspace could be judged). A test of the switch itself asks for the starter plan
        // for workspace B ("Erp:Seed:GateSecondPlan": "starter") and gets the real limits of that plan.
        var key = context.Plan.Profile switch
        {
            SeedProfile.Demo => first ? PlanCatalog.Full : PlanCatalog.Starter,
            SeedProfile.Gate => first || configuration["Erp:Seed:GateSecondPlan"] != PlanCatalog.Starter ? PlanCatalog.Full : PlanCatalog.Starter,
            _ => PlanCatalog.Starter,
        };
        var plan = plans.Find(key)!;
        // The seeded second demo workspace holds thousands of users and files for the volume runs, far past the starter limits:
        // its modules are the starter's, its limits are none.
        var limited = context.Plan.Profile != SeedProfile.Demo;
        db.Plans.Add(new TenantPlan { PlanKey = plan.Key, Modules = [.. plan.Modules], MaxUsers = limited ? plan.MaxUsers : null, MaxStorageBytes = limited ? plan.MaxStorageBytes : null });
        await db.SaveChangesAsync(cancellationToken);
    }
}
