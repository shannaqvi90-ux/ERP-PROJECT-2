using Erp.Kernel.Modules;

namespace Erp.Modules.Platform.Plans;

/// <summary>A plan: a name in both languages, the switchable modules it turns on and its limits (null: none).</summary>
public sealed record PlanDefinition(string Key, string NameEn, string NameAr, IReadOnlyList<string> Modules, int? MaxUsers, long? MaxStorageBytes);

/// <summary>
/// The plans the platform offers. A plan is a starting point: it sets the switchable modules and the
/// limits of a tenant; an operator may then turn a module on or off for one tenant. Prices are not
/// here (billing needs a paid service, a human gate). Plans that name modules must name registered ones.
/// </summary>
public sealed class PlanCatalog(ModuleCatalog modules)
{
    public const string Starter = "starter";
    public const string Standard = "standard";
    public const string Full = "full";

    /// <summary>The platform core alone (no business module) with no limit: the second demo workspace, which holds thousands of
    /// users and files for the volume runs, is on it (critic p17 round 2: it showed "Starter" with no limit, against the starter
    /// plan's 50 users).</summary>
    public const string Core = "core";

    /// <summary>The plan of a tenant whose plan is a signed licence file.</summary>
    public const string Licence = "licence";

    private const long Gigabyte = 1024L * 1024 * 1024;

    public IReadOnlyList<PlanDefinition> All { get; } =
    [
        new(Starter, "Starter", "الأساسية", [], 50, 50 * Gigabyte),
        new(Standard, "Standard", "القياسية", [.. modules.SwitchableModules.Select(m => m.Name)], 50, 50 * Gigabyte),
        new(Full, "Full", "الكاملة", [.. modules.SwitchableModules.Select(m => m.Name)], null, null),
        new(Core, "Core, no limits", "النواة دون حدود", [], null, null),
    ];

    public PlanDefinition? Find(string key) => All.FirstOrDefault(p => p.Key == key);
}
