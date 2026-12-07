using Erp.Modules.Platform.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Plans;

/// <summary>The plan's limits against what the workspace uses (<see cref="IPlanUsage"/>).</summary>
internal sealed class PlanLimits(PlatformDbContext db, IPlanUsageReader usage) : IPlanLimits
{
    public async Task<LimitRefusal?> RefuseAsync(string limit, long adding, CancellationToken cancellationToken)
    {
        var plan = await db.Plans.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var max = MaxOf(plan, limit);
        if (max is null)
        {
            return null;
        }
        var used = await usage.UsedAsync(limit, cancellationToken);
        return used + adding > max ? new LimitRefusal(limit, max.Value, used) : null;
    }

    public static long? MaxOf(TenantPlan? plan, string limit) => limit switch
    {
        PlanLimit.Users => plan?.MaxUsers,
        PlanLimit.StorageBytes => plan?.MaxStorageBytes,
        _ => null,
    };
}
