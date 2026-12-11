using Erp.Kernel.Modules;
using Erp.Modules.Platform.Contracts;
using Erp.Modules.Platform.Licences;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Plans;

/// <summary>A refusal of an operator change, with a stable code (<c>problem.platform.&lt;code&gt;</c>) and its arguments.</summary>
public sealed class PlatformException(string code, params object[] args) : Exception(code)
{
    public string Code { get; } = code;
    public object[] Args { get; } = args;
}

/// <summary>
/// The operator's changes to one tenant's plan, run inside a unit of work bound to that tenant (so
/// row-level security applies and the audit trail records who changed what). The same checks apply
/// whether the plan was chosen by an operator or comes from a licence file.
/// </summary>
public sealed class PlanService(PlatformDbContext db, ModuleCatalog catalog, PlanCatalog plans, IPlanUsageReader usage, ITenantLifecycle lifecycle,
    ITenantDirectory tenants, LicenceVerifier verifier, TimeProvider clock)
{
    private async Task<TenantPlan> RowAsync(CancellationToken cancellationToken)
    {
        var row = await db.Plans.SingleOrDefaultAsync(cancellationToken);
        if (row is not null)
        {
            return row;
        }
        var starter = plans.Find(PlanCatalog.Starter)!;
        row = new TenantPlan { PlanKey = starter.Key, Modules = [.. starter.Modules], MaxUsers = starter.MaxUsers, MaxStorageBytes = starter.MaxStorageBytes };
        db.Plans.Add(row);
        return row;
    }

    /// <summary>The tenant's plan record (made on first use from the starter plan).</summary>
    public Task<TenantPlan> GetAsync(CancellationToken cancellationToken) => RowAsync(cancellationToken);

    public async Task SetPlanAsync(string planKey, CancellationToken cancellationToken)
    {
        var plan = plans.Find(planKey) ?? throw new PlatformException("planUnknown", planKey, string.Join(", ", plans.All.Select(p => p.Key)));
        var row = await RowAsync(cancellationToken);
        if (row.Source == PlanSource.Licence)
        {
            throw new PlatformException("planFromLicence");
        }
        await EnsureWithinAsync(plan.MaxUsers, plan.MaxStorageBytes, cancellationToken);
        row.PlanKey = plan.Key;
        row.Modules = [.. plan.Modules];
        row.MaxUsers = plan.MaxUsers;
        row.MaxStorageBytes = plan.MaxStorageBytes;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetModuleAsync(string module, bool on, CancellationToken cancellationToken)
    {
        if (!catalog.IsSwitchable(module))
        {
            throw new PlatformException(catalog.FindModule(module) is null ? "moduleUnknown" : "moduleCore", module);
        }
        var row = await RowAsync(cancellationToken);
        if (row.Source == PlanSource.Licence)
        {
            throw new PlatformException("planFromLicence");
        }
        var current = row.Modules.ToHashSet(StringComparer.Ordinal);
        if (current.Contains(module) == on)
        {
            throw new PlatformException(on ? "moduleAlreadyOn" : "moduleAlreadyOff", module);
        }
        if (on)
        {
            var missing = catalog.FindModule(module)!.Module.Requires.Where(r => !current.Contains(r)).ToList();
            if (missing.Count > 0)
            {
                throw new PlatformException("moduleNeeds", module, string.Join(", ", missing));
            }
            current.Add(module);
        }
        else
        {
            var needing = catalog.SwitchableModules.Where(m => current.Contains(m.Name) && m.Module.Requires.Contains(module)).Select(m => m.Name).ToList();
            if (needing.Count > 0)
            {
                throw new PlatformException("moduleNeededBy", module, string.Join(", ", needing));
            }
            current.Remove(module);
        }
        row.Modules = [.. catalog.SwitchableModules.Select(m => m.Name).Where(current.Contains)];
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SuspendAsync(CancellationToken cancellationToken) => await MoveAsync(PlanState.Suspended, null, cancellationToken);

    public async Task ReactivateAsync(CancellationToken cancellationToken) => await MoveAsync(PlanState.Active, null, cancellationToken);

    /// <summary>Closes the tenant: every sign-in and job stops at once; the data stays for the retention period (a
    /// statutory period the owner sets, never chosen here) and the tenant's full export stays available to it.</summary>
    public async Task CloseAsync(int retentionDays, CancellationToken cancellationToken)
    {
        if (retentionDays is < 1 or > 3650)
        {
            throw new PlatformException("retentionRange");
        }
        await MoveAsync(PlanState.Closing, retentionDays, cancellationToken);
    }

    private async Task MoveAsync(string state, int? retentionDays, CancellationToken cancellationToken)
    {
        var row = await RowAsync(cancellationToken);
        if (row.State == state)
        {
            throw new PlatformException("stateAlready", state);
        }
        var now = clock.GetUtcNow();
        row.State = state;
        row.ClosedAt = state == PlanState.Closing ? now : null;
        row.RetentionUntil = retentionDays is { } days ? now.AddDays(days) : null;
        await db.SaveChangesAsync(cancellationToken);
        await lifecycle.SetSuspendedAsync(state != PlanState.Active, cancellationToken);
    }

    /// <summary>Sets the tenant's plan from a signed licence file: refused when the file is altered, not made for this
    /// tenant, already past its end date, or names a module this product does not have.</summary>
    public async Task ApplyLicenceAsync(string fileText, CancellationToken cancellationToken)
    {
        var (payload, problem) = verifier.Verify(fileText);
        if (payload is null)
        {
            throw new PlatformException(problem!);
        }
        var tenant = await tenants.GetCurrentAsync(cancellationToken) ?? throw new PlatformException("tenantInactive");
        if (!string.Equals(payload.Holder, tenant.Code, StringComparison.Ordinal))
        {
            throw new PlatformException(LicenceProblem.Foreign, payload.Holder);
        }
        if (payload.ValidUntil < clock.GetUtcNow())
        {
            throw new PlatformException(LicenceProblem.Expired, payload.ValidUntil.ToString("yyyy-MM-dd"));
        }
        var unknown = payload.Modules.Where(m => !catalog.IsSwitchable(m)).ToList();
        if (unknown.Count > 0)
        {
            throw new PlatformException(LicenceProblem.UnknownModule, string.Join(", ", unknown));
        }
        var modules = catalog.SwitchableModules.Select(m => m.Name).Where(payload.Modules.Contains).ToList();
        foreach (var name in modules)
        {
            var missing = catalog.FindModule(name)!.Module.Requires.Where(r => !modules.Contains(r)).ToList();
            if (missing.Count > 0)
            {
                throw new PlatformException("moduleNeeds", name, string.Join(", ", missing));
            }
        }
        await EnsureWithinAsync(payload.MaxUsers, payload.MaxStorageBytes, cancellationToken);
        var row = await RowAsync(cancellationToken);
        row.PlanKey = PlanCatalog.Licence;
        row.Source = PlanSource.Licence;
        row.Modules = [.. modules];
        row.MaxUsers = payload.MaxUsers;
        row.MaxStorageBytes = payload.MaxStorageBytes;
        row.LicenceId = payload.Id;
        row.LicenceHolder = payload.Holder;
        row.LicenceValidUntil = payload.ValidUntil;
        row.LicenceGraceDays = payload.GraceDays;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>A plan change may not set a limit below what the tenant already uses.</summary>
    private async Task EnsureWithinAsync(int? maxUsers, long? maxStorage, CancellationToken cancellationToken)
    {
        if (maxUsers is { } users && await usage.UsedAsync(PlanLimit.Users, cancellationToken) is var usedUsers && usedUsers > users)
        {
            throw new PlatformException("limitBelowUse", PlanLimit.Users, users, usedUsers);
        }
        if (maxStorage is { } bytes && await usage.UsedAsync(PlanLimit.StorageBytes, cancellationToken) is var usedBytes && usedBytes > bytes)
        {
            throw new PlatformException("limitBelowUse", PlanLimit.StorageBytes, bytes, usedBytes);
        }
    }
}

/// <summary>What the workspace uses of each limit (the sum of every module's <see cref="IPlanUsage"/>).</summary>
public interface IPlanUsageReader
{
    Task<long> UsedAsync(string limit, CancellationToken cancellationToken);
}

internal sealed class PlanUsageReader(IEnumerable<IPlanUsage> usages) : IPlanUsageReader
{
    public async Task<long> UsedAsync(string limit, CancellationToken cancellationToken) =>
        usages.FirstOrDefault(u => u.Limit == limit) is { } source ? await source.UsedAsync(cancellationToken) : 0;
}
