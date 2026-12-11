using Erp.Kernel.Data;
using Erp.Modules.Platform.Contracts;
using Npgsql;

namespace Erp.Modules.Platform.Plans;

/// <summary>The plan's limits against what the workspace uses (<see cref="IPlanUsage"/>).</summary>
internal sealed class PlanLimits(ErpDbSession session, IPlanUsageReader usage) : IPlanLimits
{
    /// <summary>The workspace's plan row, locked until the unit of work ends: two requests of the same workspace that would each add
    /// one more user or file are checked one after the other, each counting what the other wrote (critic p17 round 2: twelve
    /// concurrent creations at 49 of 50 users all passed the check). Row-level security limits it to the bound workspace.</summary>
    private const string LockStatement = "SELECT max_users, max_storage_bytes FROM platform.tenant_plans WHERE tenant_id = @tenant FOR UPDATE";

    public async Task<LimitRefusal?> RefuseAsync(string limit, long adding, CancellationToken cancellationToken)
    {
        TenantPlan? plan = null;
        await using (var command = new NpgsqlCommand(LockStatement, session.Connection, session.Transaction))
        {
            command.Parameters.AddWithValue("tenant", session.TenantId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                plan = new TenantPlan
                {
                    MaxUsers = reader.IsDBNull(0) ? null : reader.GetInt32(0),
                    MaxStorageBytes = reader.IsDBNull(1) ? null : reader.GetInt64(1),
                };
            }
        }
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
