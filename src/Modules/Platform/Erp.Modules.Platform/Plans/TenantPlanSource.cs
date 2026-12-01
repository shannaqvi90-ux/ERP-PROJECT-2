using Erp.Kernel.Modules;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Plans;

/// <summary>Reads the plan of the tenant the unit of work is bound to for the kernel: one statement,
/// kept for the scope. A tenant with no plan record has no switchable module on and no limit.</summary>
internal sealed class TenantPlanSource(PlatformDbContext db, ModuleCatalog catalog, TimeProvider clock) : ITenantPlanSource
{
    private TenantPlanState? _state;

    public async Task<TenantPlanState> GetAsync(CancellationToken cancellationToken)
    {
        if (_state is not null)
        {
            return _state;
        }
        var plan = await db.Plans.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (plan is null)
        {
            return _state = new TenantPlanState(new HashSet<string>(), false);
        }
        var on = plan.Modules.Where(catalog.IsSwitchable).ToHashSet(StringComparer.Ordinal);
        return _state = new TenantPlanState(on, WritesStopped(plan, clock.GetUtcNow()), plan.State == PlanState.Active);
    }

    /// <summary>A licence past its end date and its grace period leaves the data readable and exportable but takes no new writes.</summary>
    public static bool WritesStopped(TenantPlan plan, DateTimeOffset now) =>
        plan.Source == PlanSource.Licence && plan.LicenceValidUntil is { } end && now > end.AddDays(plan.LicenceGraceDays ?? 0);
}
