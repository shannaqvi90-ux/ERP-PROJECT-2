namespace Erp.Modules.Platform.Contracts;

public static class PlatformPermissions
{
    /// <summary>See which modules the workspace has on or off.</summary>
    public const string ModulesRead = "platform.modules.read";

    /// <summary>See the workspace's plan, its limits and its use against them.</summary>
    public const string PlanRead = "platform.plan.read";

    public static readonly IReadOnlyList<string> All = [ModulesRead, PlanRead];
}
