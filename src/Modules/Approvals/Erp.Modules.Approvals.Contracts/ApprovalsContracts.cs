using Erp.Kernel.Money;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Approvals.Contracts;

/// <summary>Permissions of the approvals module.</summary>
public static class ApprovalsPermissions
{
    /// <summary>See the approval rules: what needs approval and who approves it.</summary>
    public const string RulesRead = "approvals.rules.read";

    /// <summary>Add an approval rule.</summary>
    public const string RulesCreate = "approvals.rules.create";

    /// <summary>Change an approval rule: its condition, steps and approvers, or switch it off. Requests already waiting keep the steps they were submitted with.</summary>
    public const string RulesUpdate = "approvals.rules.update";

    /// <summary>See every approval request of the workspace and its history.</summary>
    public const string RequestsRead = "approvals.requests.read";

    /// <summary>Send a record for approval and call it back (besides the record kind's own permission).</summary>
    public const string RequestsSubmit = "approvals.requests.submit";

    /// <summary>Approve or reject a request that waits for the caller (as an approver, or for the person the caller stands in for).</summary>
    public const string RequestsDecide = "approvals.requests.decide";

    /// <summary>See the approvals waiting for the caller.</summary>
    public const string InboxRead = "approvals.inbox.read";

    /// <summary>See the stand-ins the caller gave and received.</summary>
    public const string DelegationsRead = "approvals.delegations.read";

    /// <summary>Hand one's own approvals to a colleague while away, and take them back.</summary>
    public const string DelegationsManage = "approvals.delegations.manage";

    /// <summary>See the demo purchase requests (the record kind that exercises approvals until business modules arrive).</summary>
    public const string DemoRead = "approvals.demo.read";

    public const string DemoCreate = "approvals.demo.create";

    public const string DemoUpdate = "approvals.demo.update";

    public static readonly IReadOnlyList<string> All =
    [
        RulesRead, RulesCreate, RulesUpdate, RequestsRead, RequestsSubmit, RequestsDecide, InboxRead, DelegationsRead, DelegationsManage, DemoRead, DemoCreate, DemoUpdate,
    ];
}

/// <summary>Where an approval request stands.</summary>
public static class RequestStatus
{
    /// <summary>Waiting for approvers; the record is locked.</summary>
    public const string Pending = "pending";

    /// <summary>Every step approved (or no rule applied); the record is released as approved.</summary>
    public const string Approved = "approved";

    /// <summary>An approver rejected it; the record is released to be changed and sent again.</summary>
    public const string Rejected = "rejected";

    /// <summary>The submitter called it back; the record is released.</summary>
    public const string Recalled = "recalled";

    public static readonly IReadOnlyList<string> All = [Pending, Approved, Rejected, Recalled];

    public static bool IsFinished(string status) => status != Pending;
}

/// <summary>What happened to a record's approval, told to the module that owns the record.</summary>
public enum ApprovalOutcome
{
    /// <summary>It was sent for approval: the record is locked.</summary>
    Pending,

    Approved,

    Rejected,

    Recalled,
}

/// <summary>
/// A kind of record people can send for approval. A module registers its kinds with
/// <see cref="ApprovalsRegistration.AddApprovable{THandler}"/>; administrators then write rules for them.
/// </summary>
/// <param name="Key">The record kind, <c>schema.table</c> of its records (for example <c>approvals.demo_requests</c>).</param>
/// <param name="LabelKey">Server string key of what one record is called ("Purchase request"), in English and Arabic.</param>
/// <param name="SubmitPermission">The permission that sends a record of this kind for approval (usually the one that changes it).</param>
/// <param name="ReadPermission">The permission that reads such records; the request's page links to the record only for readers.</param>
/// <param name="Route">The web address of one record, with <c>{id}</c> for its id, or null.</param>
/// <param name="HasAmount">True when records have an amount a rule's condition can compare ("over AED 5,000").</param>
public sealed record ApprovableType(string Key, string LabelKey, string SubmitPermission, string ReadPermission, string? Route = null, bool HasAmount = true)
{
    public IEnumerable<string> Problems()
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(Key, @"^[a-z][a-z0-9_]*\.[a-z][a-z0-9_]*$"))
        {
            yield return $"Approvable record kind '{Key}' must be schema.table.";
        }
        if (Route is not null && !Route.Contains("{id}", StringComparison.Ordinal))
        {
            yield return $"Approvable record kind '{Key}': the route must contain {{id}}.";
        }
    }
}

/// <summary>What the approvals module needs to know about a record to route it.</summary>
/// <param name="Amount">The record's amount, or null for a kind without one.</param>
/// <param name="Submittable">False while the record cannot be sent (it is not in a state to be approved, or is already waiting).</param>
public sealed record ApprovableRecord(Guid Id, string TitleEn, string TitleAr, Money? Amount, bool Submittable = true);

/// <summary>
/// Implemented by the module that owns a kind of approvable record. It reads the record's facts and applies the
/// outcome to the record (its status, its lock). The approvals module never touches another module's tables.
/// </summary>
public interface IApprovableRecords
{
    Task<ApprovableRecord?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Apply what happened to the record's approval (set its status). Called in the unit of work of the decision.</summary>
    Task ApplyOutcomeAsync(Guid id, ApprovalOutcome outcome, CancellationToken cancellationToken);
}

/// <summary>A pending request locks its record: an attempt to change or delete the record meanwhile throws this.</summary>
public sealed class RecordLockedException(string recordType, Guid recordId)
    : InvalidOperationException($"The {recordType} record {recordId} waits for approval and cannot be changed or deleted.")
{
    public string RecordType { get; } = recordType;

    public Guid RecordId { get; } = recordId;
}

/// <summary>Why a request could not be made.</summary>
public sealed class ApprovalException(string code, string message) : InvalidOperationException(message)
{
    /// <summary><c>unknownType</c>, <c>notFound</c>, <c>notSubmittable</c>, <c>alreadyPending</c>, <c>noApprover</c>.</summary>
    public string Code { get; } = code;
}

/// <summary>The request a submission made.</summary>
public sealed record SubmittedRequest(Guid RequestId, string Status, Guid? RuleId);

/// <summary>What other modules use of approvals.</summary>
public interface IApprovals
{
    /// <summary>
    /// Whether the record waits for approval. A module checks this (or calls <see cref="EnsureUnlockedAsync"/>) before it changes
    /// or deletes a record of an approvable kind.
    /// </summary>
    Task<bool> IsLockedAsync(string recordType, Guid recordId, CancellationToken cancellationToken);

    /// <summary>Throws <see cref="RecordLockedException"/> while the record waits for approval.</summary>
    Task EnsureUnlockedAsync(string recordType, Guid recordId, CancellationToken cancellationToken);

    /// <summary>
    /// Send a record for approval on behalf of the signed-in user: the first enabled rule whose condition the record meets
    /// makes a request; with no such rule the record is approved at once. The caller has checked the user may submit the record.
    /// </summary>
    Task<SubmittedRequest> SubmitAsync(string recordType, Guid recordId, string? comment, CancellationToken cancellationToken);
}

/// <summary>A registered kind with its handler (read by the approvals module).</summary>
public sealed record ApprovableRegistration(ApprovableType Type, Type Handler);

public static class ApprovalsRegistration
{
    /// <summary>Register a kind of record that can be approved and the handler that owns it (scoped).</summary>
    public static IServiceCollection AddApprovable<THandler>(this IServiceCollection services, ApprovableType type) where THandler : class, IApprovableRecords
    {
        ArgumentNullException.ThrowIfNull(type);
        var problems = type.Problems().ToList();
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(string.Join("\n", problems));
        }
        services.AddSingleton(new ApprovableRegistration(type, typeof(THandler)));
        services.AddScoped<THandler>();
        return services;
    }
}
