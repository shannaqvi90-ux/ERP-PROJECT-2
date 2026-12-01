using Erp.Kernel.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Erp.Modules.Platform.Contracts;

/// <summary>The limits a plan sets (p17). More can be added; a plan states each as a number or none.</summary>
public static class PlanLimit
{
    /// <summary>Active users of the workspace.</summary>
    public const string Users = "users";

    /// <summary>Bytes of attached files the workspace may hold.</summary>
    public const string StorageBytes = "storage";

    public static readonly IReadOnlyList<string> All = [Users, StorageBytes];
}

/// <summary>What the workspace uses of one limit now. Implemented by the module that owns the thing
/// counted (identity counts active users, attachments counts file bytes); the platform module adds
/// them up against the plan.</summary>
public interface IPlanUsage
{
    /// <summary>One of <see cref="PlanLimit"/>.</summary>
    string Limit { get; }

    /// <summary>The use of the tenant the unit of work is bound to.</summary>
    Task<long> UsedAsync(CancellationToken cancellationToken);
}

/// <summary>A change that would go past a limit of the plan.</summary>
/// <param name="Limit">One of <see cref="PlanLimit"/>.</param>
/// <param name="Max">What the plan allows.</param>
/// <param name="Used">What the workspace uses now.</param>
public sealed record LimitRefusal(string Limit, long Max, long Used);

/// <summary>The plan's limits, checked on the server before anything is written, so a refusal leaves
/// no partial write (the caller asks first, then writes).</summary>
public interface IPlanLimits
{
    /// <summary>Null when adding <paramref name="adding"/> to the use of <paramref name="limit"/> stays within the
    /// plan (or the plan sets none); otherwise the refusal.</summary>
    Task<LimitRefusal?> RefuseAsync(string limit, long adding, CancellationToken cancellationToken);
}

public static class PlanLimitProblems
{
    /// <summary>The 403 answer for a refusal, in the request's language (<c>plan.limit.users</c>, <c>plan.limit.storage</c>).</summary>
    public static ProblemHttpResult Result(HttpContext http, LimitRefusal refusal) =>
        Problems.Result(http, StatusCodes.Status403Forbidden, refusal.Limit == PlanLimit.Users ? "plan.limit.users" : "plan.limit.storage", null, refusal.Max, refusal.Used);
}

public static class PlanChecks
{
    /// <summary>The refusal answer when adding <paramref name="adding"/> to the use of <paramref name="limit"/> would go past
    /// the plan, else null. Call it before writing anything.</summary>
    public static async Task<ProblemHttpResult?> RefuseAsync(HttpContext http, string limit, long adding, CancellationToken cancellationToken)
    {
        var limits = http.RequestServices.GetService(typeof(IPlanLimits)) as IPlanLimits;
        return limits is not null && await limits.RefuseAsync(limit, adding, cancellationToken) is { } refusal ? PlanLimitProblems.Result(http, refusal) : null;
    }
}
