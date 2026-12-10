using System.Collections.Frozen;
using System.Text.Json;
using Erp.Kernel.Money;
using Erp.Kernel.Security;
using Erp.Modules.Approvals.Contracts;
using Erp.Modules.Identity.Contracts;
using Erp.Modules.Notifications.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Approvals.Engine;

/// <summary>The registered kinds of approvable record. Refuses two registrations of one kind at start-up.</summary>
public sealed class ApprovableTypes
{
    private readonly FrozenDictionary<string, ApprovableRegistration> _byKey;

    public ApprovableTypes(IEnumerable<ApprovableRegistration> registrations)
    {
        var list = registrations.ToList();
        var duplicates = list.GroupBy(r => r.Type.Key, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
        {
            throw new InvalidOperationException($"Approvable record kinds registered twice: {string.Join(", ", duplicates)}");
        }
        _byKey = list.ToFrozenDictionary(r => r.Type.Key, StringComparer.Ordinal);
        All = [.. list.Select(r => r.Type).OrderBy(t => t.Key, StringComparer.Ordinal)];
    }

    public IReadOnlyList<ApprovableType> All { get; }

    public ApprovableType? Find(string key) => _byKey.TryGetValue(key, out var found) ? found.Type : null;

    public Type? HandlerOf(string key) => _byKey.TryGetValue(key, out var found) ? found.Handler : null;
}

/// <summary>One approver of a step as the request keeps it.</summary>
public sealed record StepApprover(string Kind, Guid Id);

/// <summary>
/// Runs approvals: sends a record through the first rule it meets, asks each step's approvers in turn, and
/// finishes the request on the last approval, a rejection or a recall, telling the record's own module and the people
/// concerned. Every change is made in the caller's unit of work, so a request, its tasks, its history, the record's
/// new state and the notifications exist together or not at all.
/// </summary>
public sealed class ApprovalEngine(
    ApprovalsDbContext db, ApprovableTypes types, IServiceProvider services, IUserDirectory users, INotifications notifications, ICurrentUser user, TimeProvider clock) : IApprovals
{
    private IApprovableRecords Handler(string recordType) =>
        (IApprovableRecords)services.GetRequiredService(types.HandlerOf(recordType) ?? throw new ApprovalException("unknownType", recordType));

    public Task<bool> IsLockedAsync(string recordType, Guid recordId, CancellationToken cancellationToken) =>
        db.Requests.AsNoTracking().AnyAsync(r => r.RecordType == recordType && r.RecordId == recordId && r.Status == RequestStatus.Pending, cancellationToken);

    public async Task EnsureUnlockedAsync(string recordType, Guid recordId, CancellationToken cancellationToken)
    {
        if (await IsLockedAsync(recordType, recordId, cancellationToken))
        {
            throw new RecordLockedException(recordType, recordId);
        }
    }

    internal DateOnly Today => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    /// <summary>The people whose approvals the user stands in for today.</summary>
    internal async Task<IReadOnlyList<Guid>> StandingInForAsync(Guid me, CancellationToken cancellationToken)
    {
        var today = Today;
        return await db.Delegations.AsNoTracking()
            .Where(d => d.ToUserId == me && d.IsEnabled && d.StartsOn <= today && d.EndsOn >= today).Select(d => d.FromUserId).Distinct().ToListAsync(cancellationToken);
    }

    public async Task<SubmittedRequest> SubmitAsync(string recordType, Guid recordId, string? comment, CancellationToken cancellationToken)
    {
        var type = types.Find(recordType) ?? throw new ApprovalException("unknownType", recordType);
        var handler = Handler(recordType);
        var record = await handler.FindAsync(recordId, cancellationToken) ?? throw new ApprovalException("notFound", recordType);
        if (!record.Submittable)
        {
            throw new ApprovalException("notSubmittable", recordType);
        }
        if (await IsLockedAsync(recordType, recordId, cancellationToken))
        {
            throw new ApprovalException("alreadyPending", recordType);
        }
        var me = user.UserId;
        var summary = (await users.GetAsync([me], cancellationToken)).GetValueOrDefault(me);
        var now = clock.GetUtcNow();
        var rules = await db.Rules.AsNoTracking().Where(r => r.RecordType == recordType && r.IsEnabled).OrderBy(r => r.Priority).ThenBy(r => r.Name).ToListAsync(cancellationToken);
        var rule = rules.FirstOrDefault(r => Matches(r, type.HasAmount ? record.Amount : null));
        var request = new ApprovalRequest
        {
            RuleId = rule?.Id,
            RuleName = rule?.Name ?? "",
            RecordType = recordType,
            RecordId = recordId,
            RecordTitleEn = Cut(record.TitleEn, ApprovalsDbContext.TitleLength),
            RecordTitleAr = Cut(string.IsNullOrWhiteSpace(record.TitleAr) ? record.TitleEn : record.TitleAr, ApprovalsDbContext.TitleLength),
            Status = RequestStatus.Pending,
            SubmittedBy = me,
            SubmittedByNameEn = summary?.NameFor("en") ?? "",
            SubmittedByNameAr = summary?.NameFor("ar") ?? "",
            SubmittedAt = now,
            SubmitComment = comment,
        };
        if (record.Amount is { } amount && amount.IsInitialised)
        {
            request.SubjectAmount = amount.Amount;
            request.SubjectCurrency = amount.Currency;
            request.SubjectExchangeRate = amount.ExchangeRate;
            request.SubjectBaseAmount = amount.BaseAmount;
            request.SubjectBaseCurrency = amount.BaseCurrency;
        }

        var ruleSteps = rule is null ? [] : await db.RuleSteps.AsNoTracking().Where(s => s.RuleId == rule.Id).OrderBy(s => s.Position).ToListAsync(cancellationToken);
        if (rule is null || ruleSteps.Count == 0)
        {
            // No rule asks for approval of this record (or the rule it meets has no steps: "no approval needed from this amount down"): it is
            // approved at once, and the history says why.
            request.Status = RequestStatus.Approved;
            request.DecidedAt = now;
            request.RuleId = rule?.Id;
            request.RuleName = rule?.Name ?? "";
            db.Requests.Add(request);
            AddEvent(request, EventKinds.Submitted, me, null, null, comment);
            AddEvent(request, EventKinds.AutoApproved, null, null, null, null);
            await db.SaveChangesAsync(cancellationToken);
            await handler.ApplyOutcomeAsync(recordId, ApprovalOutcome.Approved, cancellationToken);
            return new SubmittedRequest(request.Id, request.Status, rule?.Id);
        }

        var steps = ruleSteps;
        var stepIds = steps.Select(s => s.Id).ToList();
        var approvers = await db.RuleApprovers.AsNoTracking().Where(a => stepIds.Contains(a.StepId)).ToListAsync(cancellationToken);
        db.Requests.Add(request);
        var made = new List<RequestStep>();
        foreach (var step in steps)
        {
            var named = approvers.Where(a => a.StepId == step.Id).Select(a => new StepApprover(a.ApproverKind, a.ApproverId)).ToList();
            var requestStep = new RequestStep
            {
                RequestId = request.Id,
                Position = step.Position,
                StepName = step.StepName,
                Mode = step.Mode,
                Status = StepStatuses.Waiting,
                Approvers = JsonSerializer.Serialize(named, StepJson),
            };
            // A step nobody may decide cannot start: refuse the submission now rather than stall later.
            if ((await ResolveAsync(named, me, cancellationToken)).Count == 0)
            {
                throw new ApprovalException("noApprover", step.StepName);
            }
            made.Add(requestStep);
            db.RequestSteps.Add(requestStep);
        }
        AddEvent(request, EventKinds.Submitted, me, null, null, comment);
        request.CurrentPosition = made[0].Position;
        await StartStepAsync(request, made[0], cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await handler.ApplyOutcomeAsync(recordId, ApprovalOutcome.Pending, cancellationToken);
        return new SubmittedRequest(request.Id, request.Status, rule.Id);
    }

    /// <summary>The way a step's named approvers are kept (a new set of options each time: nothing process-wide to change).</summary>
    internal static JsonSerializerOptions StepJson => new(JsonSerializerDefaults.Web);

    internal static bool Matches(ApprovalRule rule, Money? amount)
    {
        if (rule.ConditionKind == ConditionKinds.Always)
        {
            return true;
        }
        if (amount is not { } money || !money.IsInitialised)
        {
            return false;
        }
        // A record whose base currency is not the rule's cannot be compared: it asks for approval (the safe side).
        if (!string.Equals(money.BaseCurrency, rule.ThresholdCurrency, StringComparison.Ordinal))
        {
            return true;
        }
        var threshold = rule.ThresholdValue ?? 0m;
        return rule.ConditionKind == ConditionKinds.AmountAbove ? money.BaseAmount > threshold : money.BaseAmount >= threshold;
    }

    /// <summary>The people who may decide for the named approvers: roles resolved to their people, the submitter left out
    /// (nobody approves their own request) and everyone without the permission to decide left out.</summary>
    internal async Task<IReadOnlyList<(Guid UserId, Guid? ViaRole)>> ResolveAsync(IReadOnlyList<StepApprover> named, Guid submitter, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, Guid?>();
        foreach (var approver in named)
        {
            if (approver.Kind == ApproverKinds.User)
            {
                result.TryAdd(approver.Id, null);
            }
            else
            {
                foreach (var person in await users.GetUsersInRoleAsync(approver.Id, cancellationToken))
                {
                    result.TryAdd(person.Id, approver.Id);
                }
            }
        }
        result.Remove(submitter);
        var eligible = new List<(Guid, Guid?)>();
        var existing = await users.GetAsync([.. result.Keys], cancellationToken);
        foreach (var (id, via) in result)
        {
            if (existing.ContainsKey(id) && (await users.GetPermissionsAsync(id, cancellationToken)).Contains(ApprovalsPermissions.RequestsDecide))
            {
                eligible.Add((id, via));
            }
        }
        return eligible;
    }

    /// <summary>Starts a step: asks each of its approvers (and the people standing in for them) and records it.</summary>
    private async Task StartStepAsync(ApprovalRequest request, RequestStep step, CancellationToken cancellationToken)
    {
        step.Status = StepStatuses.Active;
        request.CurrentPosition = step.Position;
        var named = JsonSerializer.Deserialize<List<StepApprover>>(step.Approvers, StepJson) ?? [];
        var people = await ResolveAsync(named, request.SubmittedBy, cancellationToken);
        AddEvent(request, EventKinds.StepStarted, null, null, step.Position, null);
        if (people.Count == 0)
        {
            // Everyone who could decide is gone (roles emptied, permission withdrawn) since the request was sent.
            step.Status = StepStatuses.Rejected;
            await FinishAsync(request, RequestStatus.Rejected, EventKinds.NoApprover, null, null, null, cancellationToken);
            return;
        }
        var today = Today;
        foreach (var (userId, via) in people)
        {
            db.Tasks.Add(new RequestTask { RequestId = request.Id, StepId = step.Id, UserId = userId, ViaRoleId = via });
            await SendAsync(userId, ApprovalKinds.Requested, "notification.approvals.requested.title", "notification.approvals.requested.body",
                [request.RecordTitleEn, step.StepName], $"/approvals/inbox/{request.Id}", request, cancellationToken);
            foreach (var standIn in await db.Delegations.AsNoTracking().Where(d => d.FromUserId == userId && d.IsEnabled && d.StartsOn <= today && d.EndsOn >= today).Select(d => d.ToUserId).ToListAsync(cancellationToken))
            {
                await SendAsync(standIn, ApprovalKinds.Delegated, "notification.approvals.delegated.title", "notification.approvals.delegated.body",
                    [request.RecordTitleEn], $"/approvals/inbox/{request.Id}", request, cancellationToken);
            }
        }
    }

    public async Task<ApprovalRequest> ApproveAsync(Guid requestId, string? comment, CancellationToken cancellationToken)
    {
        var (request, task, step) = await LoadForDecisionAsync(requestId, cancellationToken);
        var me = user.UserId;
        var now = clock.GetUtcNow();
        task.Status = TaskStatuses.Approved;
        task.DecidedAt = now;
        task.DecidedBy = me;
        task.Comment = comment;
        AddEvent(request, EventKinds.Approved, me, task.UserId != me ? task.UserId : null, step.Position, comment);
        var stillOpen = await db.Tasks.Where(t => t.StepId == step.Id && t.Status == TaskStatuses.Open && t.Id != task.Id).ToListAsync(cancellationToken);
        if (step.Mode == StepModes.All && stillOpen.Count > 0)
        {
            Touch(request);
            await db.SaveChangesAsync(cancellationToken);
            return request;
        }
        foreach (var other in stillOpen)
        {
            other.Status = TaskStatuses.Released;
        }
        step.Status = StepStatuses.Approved;
        AddEvent(request, EventKinds.StepApproved, null, null, step.Position, null);
        var next = await db.RequestSteps.Where(s => s.RequestId == request.Id && s.Position > step.Position).OrderBy(s => s.Position).FirstOrDefaultAsync(cancellationToken);
        if (next is null)
        {
            await FinishAsync(request, RequestStatus.Approved, EventKinds.Completed, me, null, null, cancellationToken);
        }
        else
        {
            Touch(request);
            await StartStepAsync(request, next, cancellationToken);
        }
        await db.SaveChangesAsync(cancellationToken);
        if (request.Status == RequestStatus.Approved)
        {
            await Handler(request.RecordType).ApplyOutcomeAsync(request.RecordId, ApprovalOutcome.Approved, cancellationToken);
        }
        else if (request.Status == RequestStatus.Rejected)
        {
            await Handler(request.RecordType).ApplyOutcomeAsync(request.RecordId, ApprovalOutcome.Rejected, cancellationToken);
        }
        return request;
    }

    public async Task<ApprovalRequest> RejectAsync(Guid requestId, string comment, CancellationToken cancellationToken)
    {
        var (request, task, step) = await LoadForDecisionAsync(requestId, cancellationToken);
        var me = user.UserId;
        task.Status = TaskStatuses.Rejected;
        task.DecidedAt = clock.GetUtcNow();
        task.DecidedBy = me;
        task.Comment = comment;
        step.Status = StepStatuses.Rejected;
        AddEvent(request, EventKinds.Rejected, me, task.UserId != me ? task.UserId : null, step.Position, comment);
        await FinishAsync(request, RequestStatus.Rejected, null, me, comment, task.UserId != me ? task.UserId : null, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await Handler(request.RecordType).ApplyOutcomeAsync(request.RecordId, ApprovalOutcome.Rejected, cancellationToken);
        return request;
    }

    public async Task<ApprovalRequest> RecallAsync(Guid requestId, string? comment, CancellationToken cancellationToken)
    {
        var request = await db.Requests.SingleOrDefaultAsync(r => r.Id == requestId, cancellationToken) ?? throw new ApprovalException("notFound", "request");
        var me = user.UserId;
        if (request.SubmittedBy != me)
        {
            throw new ApprovalException("notSubmitter", "recall");
        }
        // Called back already (a second tab, a repeated key press): what the sender asks for holds, so the request is answered as it
        // is, with no second history line or notification, the way a finished job's cancel is answered. A decided request was not
        // called back: that stays a conflict, so the sender learns it was approved or rejected first.
        if (request.Status == RequestStatus.Recalled)
        {
            return request;
        }
        if (request.Status != RequestStatus.Pending)
        {
            throw new ApprovalException("notPending", request.Status);
        }
        var waiting = await db.Tasks.Where(t => t.RequestId == requestId && t.Status == TaskStatuses.Open).ToListAsync(cancellationToken);
        var position = request.CurrentPosition;
        await FinishAsync(request, RequestStatus.Recalled, EventKinds.Recalled, me, comment, null, cancellationToken, position);
        foreach (var task in waiting)
        {
            await SendAsync(task.UserId, ApprovalKinds.Recalled, "notification.approvals.recalled.title", "notification.approvals.recalled.body",
                [request.RecordTitleEn], null, request, cancellationToken);
        }
        await db.SaveChangesAsync(cancellationToken);
        await Handler(request.RecordType).ApplyOutcomeAsync(request.RecordId, ApprovalOutcome.Recalled, cancellationToken);
        return request;
    }

    /// <summary>Loads a pending request with the caller's open task of its active step (their own, or one of someone they stand in for today).</summary>
    private async Task<(ApprovalRequest Request, RequestTask Task, RequestStep Step)> LoadForDecisionAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var request = await db.Requests.SingleOrDefaultAsync(r => r.Id == requestId, cancellationToken) ?? throw new ApprovalException("notFound", "request");
        if (request.Status != RequestStatus.Pending)
        {
            throw new ApprovalException("notPending", request.Status);
        }
        var me = user.UserId;
        var onBehalf = await StandingInForAsync(me, cancellationToken);
        var open = await db.Tasks.Where(t => t.RequestId == requestId && t.Status == TaskStatuses.Open && (t.UserId == me || onBehalf.Contains(t.UserId))).ToListAsync(cancellationToken);
        var task = open.FirstOrDefault(t => t.UserId == me) ?? open.FirstOrDefault() ?? throw new ApprovalException("notApprover", "decide");
        var step = await db.RequestSteps.SingleAsync(s => s.Id == task.StepId, cancellationToken);
        Touch(request);
        return (request, task, step);
    }

    /// <summary>Makes the request row part of the save, so two decisions at the same moment cannot both win (the second gets a conflict).</summary>
    private void Touch(ApprovalRequest request) => db.Entry(request).Property(r => r.UpdatedAt).IsModified = true;

    private async Task FinishAsync(ApprovalRequest request, string status, string? eventKind, Guid? actor, string? comment, Guid? onBehalfOf, CancellationToken cancellationToken, int? position = null)
    {
        var now = clock.GetUtcNow();
        // The rows this unit of work already changed come back from the query as they are in memory (not yet saved): only the ones still open count.
        var open = (await db.Tasks.Where(t => t.RequestId == request.Id && t.Status == TaskStatuses.Open).ToListAsync(cancellationToken)).Where(t => t.Status == TaskStatuses.Open);
        foreach (var task in open)
        {
            task.Status = TaskStatuses.Released;
        }
        var steps = (await db.RequestSteps.Where(s => s.RequestId == request.Id && (s.Status == StepStatuses.Waiting || s.Status == StepStatuses.Active)).ToListAsync(cancellationToken))
            .Where(s => s.Status is StepStatuses.Waiting or StepStatuses.Active);
        foreach (var step in steps)
        {
            step.Status = StepStatuses.Released;
        }
        request.Status = status;
        request.DecidedAt = now;
        request.CurrentPosition = null;
        if (status == RequestStatus.Rejected)
        {
            request.DecisionComment = comment;
        }
        if (eventKind is not null)
        {
            AddEvent(request, eventKind, actor, onBehalfOf, position, comment);
        }
        Touch(request);
        if (status is RequestStatus.Approved or RequestStatus.Rejected)
        {
            var approved = status == RequestStatus.Approved;
            await SendAsync(request.SubmittedBy, ApprovalKinds.Decided,
                approved ? "notification.approvals.approved.title" : "notification.approvals.rejected.title",
                approved ? "notification.approvals.approved.body" : "notification.approvals.rejected.body",
                [request.RecordTitleEn, comment ?? ""], $"/approvals/requests/{request.Id}", request, cancellationToken);
        }
    }

    private void AddEvent(ApprovalRequest request, string kind, Guid? actor, Guid? onBehalfOf, int? position, string? comment) =>
        db.Events.Add(new RequestEvent { RequestId = request.Id, Kind = kind, ActorId = actor, OnBehalfOf = onBehalfOf, StepPosition = position, Comment = comment });

    private Task SendAsync(Guid recipient, string kind, string title, string body, object?[] args, string? link, ApprovalRequest request, CancellationToken cancellationToken) =>
        notifications.SendAsync(new NotificationMessage(recipient, kind, title, body, args, link, "approvals.requests", request.Id), cancellationToken);

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..max];
}
