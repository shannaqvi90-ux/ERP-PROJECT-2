using Erp.Kernel.Data;
using Erp.Kernel.Modules;
using Npgsql;

namespace Erp.Modules.Platform.Plans;

/// <summary>
/// Reads the plan of the tenant the unit of work is bound to for the kernel, once per scope, and says whether its modules are on,
/// its writes are stopped and it is active. A request reads it with the session itself (<see cref="ISessionPrefetch"/>: one
/// round trip with the other session reads); anything else reads it with one statement. A tenant with no plan record has
/// no switchable module on and no limit.
/// </summary>
internal sealed class TenantPlanSource(ErpDbSession session, ModuleCatalog catalog, TimeProvider clock) : ITenantPlanSource, ISessionPrefetch
{
    private TenantPlanState? _state;

    internal const string Statement = """
        SELECT modules, state, source, licence_valid_until, licence_grace_days
          FROM platform.tenant_plans
         WHERE tenant_id = @tenant
        """;

    NpgsqlBatchCommand ISessionPrefetch.Command(Guid tenantId, Guid userId)
    {
        var command = new NpgsqlBatchCommand(Statement);
        command.Parameters.AddWithValue("tenant", tenantId);
        return command;
    }

    async Task ISessionPrefetch.ReadAsync(NpgsqlDataReader reader, CancellationToken cancellationToken) =>
        _state = await ReadAsync(reader, cancellationToken);

    public async Task<TenantPlanState> GetAsync(CancellationToken cancellationToken)
    {
        if (_state is not null)
        {
            return _state;
        }
        await using var command = new NpgsqlCommand(Statement, session.Connection, session.Transaction);
        command.Parameters.AddWithValue("tenant", session.TenantId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return _state = await ReadAsync(reader, cancellationToken);
    }

    private async Task<TenantPlanState> ReadAsync(NpgsqlDataReader reader, CancellationToken cancellationToken)
    {
        if (!await reader.ReadAsync(cancellationToken))
        {
            return new TenantPlanState(new HashSet<string>(), false);
        }
        var modules = (string[])reader.GetValue(0);
        var plan = new TenantPlan
        {
            State = reader.GetString(1),
            Source = reader.GetString(2),
            LicenceValidUntil = reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3),
            LicenceGraceDays = reader.IsDBNull(4) ? null : reader.GetInt32(4),
        };
        return new TenantPlanState(modules.Where(catalog.IsSwitchable).ToHashSet(StringComparer.Ordinal), WritesStopped(plan, clock.GetUtcNow()), plan.State == PlanState.Active, plan.State == PlanState.Closing);
    }

    /// <summary>A licence past its end date and its grace period leaves the data readable and exportable but takes no new writes.</summary>
    public static bool WritesStopped(TenantPlan plan, DateTimeOffset now) =>
        plan.Source == PlanSource.Licence && plan.LicenceValidUntil is { } end && now > end.AddDays(plan.LicenceGraceDays ?? 0);
}
