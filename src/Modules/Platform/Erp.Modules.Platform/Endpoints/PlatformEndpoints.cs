using Erp.Kernel.Hosting;
using Erp.Kernel.Localization;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Platform.Contracts;
using Erp.Modules.Platform.Plans;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Platform.Endpoints;

/// <summary>One module of the product as the workspace has it.</summary>
/// <param name="Name">The module's lower-case name.</param>
/// <param name="Core">Part of the platform core: always on.</param>
/// <param name="On">True when the workspace has the module (a core module always).</param>
/// <param name="Requires">Modules this one needs.</param>
public sealed record ModuleRow(string Name, string NameEn, string NameAr, bool Core, bool On, IReadOnlyList<string> Requires);

public sealed record ModulesResponse(IReadOnlyList<ModuleRow> Modules);

/// <summary>One limit of the plan and the workspace's use against it. <c>max</c> is null when the plan sets no limit.</summary>
public sealed record LimitRow(string Limit, long? Max, long Used);

/// <summary>The licence a plan comes from, when it comes from one.</summary>
public sealed record LicenceInfo(string Id, string Holder, DateTimeOffset ValidUntil, int GraceDays, bool Expired, bool WritesStopped);

/// <summary>The workspace's plan: its name, state, limits against use and, for a closing workspace, when its data is deleted.</summary>
public sealed record PlanResponse(
    string PlanKey, string NameEn, string NameAr, string State, string Source, IReadOnlyList<string> Modules, IReadOnlyList<LimitRow> Limits,
    LicenceInfo? Licence, DateTimeOffset? RetentionUntil);

internal static class PlatformEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/modules", Modules)
            .WithName("platform.modules.list")
            .WithSummary("Every module of the product with whether this workspace has it: the core modules are always on; a business module is on or off for the workspace.")
            .RequirePermission(PlatformPermissions.ModulesRead);

        group.MapGet("/plan", Plan)
            .WithName("platform.plan.get")
            .WithSummary("The workspace's plan, the modules and limits it sets (active users, file storage), the use against each limit and, for a licence, its dates.")
            .RequirePermission(PlatformPermissions.PlanRead);
    }

    private static async Task<Ok<ModulesResponse>> Modules(PlatformDbContext db, ModuleCatalog catalog, StringCatalog strings, CancellationToken cancellationToken)
    {
        var plan = await db.Plans.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var on = plan?.Modules.ToHashSet(StringComparer.Ordinal) ?? [];
        var rows = catalog.Modules.Select(m => m.Module.Switchable
            ? new ModuleRow(m.Name, m.Module.NameEn, m.Module.NameAr, false, on.Contains(m.Name), m.Module.Requires)
            : new ModuleRow(m.Name, Name(strings, m.Name, Languages.English), Name(strings, m.Name, Languages.Arabic), true, true, [])).ToList();
        return TypedResults.Ok(new ModulesResponse(rows));
    }

    private static string Name(StringCatalog strings, string module, string language) =>
        strings.Contains("module." + module) ? strings.Get("module." + module, language) : module;

    private static async Task<Ok<PlanResponse>> Plan(PlatformDbContext db, PlanCatalog plans, IPlanUsageReader usage, TimeProvider clock, StringCatalog strings, CancellationToken cancellationToken)
    {
        var plan = await db.Plans.AsNoTracking().SingleOrDefaultAsync(cancellationToken) ?? new TenantPlan { PlanKey = PlanCatalog.Starter };
        var definition = plans.Find(plan.PlanKey);
        var nameEn = definition?.NameEn ?? strings.Get("platform.plan." + plan.PlanKey, Languages.English);
        var nameAr = definition?.NameAr ?? strings.Get("platform.plan." + plan.PlanKey, Languages.Arabic);
        var limits = new List<LimitRow>();
        foreach (var limit in PlanLimit.All)
        {
            limits.Add(new LimitRow(limit, PlanLimits.MaxOf(plan, limit), await usage.UsedAsync(limit, cancellationToken)));
        }
        var now = clock.GetUtcNow();
        var licence = plan.Source == PlanSource.Licence && plan.LicenceId is not null && plan.LicenceValidUntil is { } end
            ? new LicenceInfo(plan.LicenceId, plan.LicenceHolder ?? "", end, plan.LicenceGraceDays ?? 0, now > end, TenantPlanSource.WritesStopped(plan, now))
            : null;
        return TypedResults.Ok(new PlanResponse(plan.PlanKey, nameEn, nameAr, plan.State, plan.Source, plan.Modules, limits, licence, plan.RetentionUntil));
    }
}
