using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Erp.Kernel.Hosting;
using Erp.Kernel.Http;
using Erp.Kernel.Lists;
using Erp.Kernel.Localization;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Approvals.Contracts;
using Erp.Modules.Approvals.Engine;
using Erp.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Validator = Erp.Kernel.Http.Validator;

namespace Erp.Modules.Approvals.Requests;

/// <summary>A row of the requests list and of the inbox (its keys are the lists' column keys: <c>requestType</c>, <c>requestAmount</c>, <c>requestCurrency</c>, <c>requestStatus</c>, <c>submittedByEn</c>, <c>submittedByAr</c>).</summary>
public sealed record RequestRow(
    Guid Id,
    string RecordTitleEn,
    string RecordTitleAr,
    string RequestType,
    string TypeNameEn,
    string TypeNameAr,
    string? RequestAmount,
    string? RequestCurrency,
    string RequestStatus,
    string SubmittedByEn,
    string SubmittedByAr,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? DecidedAt,
    Guid RecordId,
    uint Version,
    [property: Description("True when the caller submitted it and it still waits: they may call it back.")] bool CanRecall);

public sealed record TaskDto(Guid Id, Guid UserId, string NameEn, string NameAr, string Status, DateTimeOffset? DecidedAt, string? DecidedByNameEn, string? DecidedByNameAr, string? Comment);

public sealed record StepDto(int Position, string StepName, string Mode, string Status, IReadOnlyList<TaskDto> Tasks);

public sealed record EventDto(string Kind, string? ActorNameEn, string? ActorNameAr, string? OnBehalfNameEn, string? OnBehalfNameAr, int? StepPosition, string? Comment, DateTimeOffset At);

/// <summary>A request as its page shows it: the record, the steps and who was asked, the history, and what the caller may do now.</summary>
public sealed record RequestDto(
    Guid Id,
    string RecordType,
    string TypeNameEn,
    string TypeNameAr,
    Guid RecordId,
    string RecordTitleEn,
    string RecordTitleAr,
    [property: Description("The web address of the record, or null when the caller may not read records of this kind.")] string? RecordRoute,
    string? Amount,
    string? Currency,
    string? ExchangeRate,
    string? BaseAmount,
    string? BaseCurrency,
    string Status,
    Guid? RuleId,
    string RuleName,
    Guid SubmittedBy,
    string SubmittedByNameEn,
    string SubmittedByNameAr,
    DateTimeOffset SubmittedAt,
    DateTimeOffset? DecidedAt,
    string? SubmitComment,
    string? DecisionComment,
    int? CurrentPosition,
    IReadOnlyList<StepDto> Steps,
    IReadOnlyList<EventDto> Events,
    [property: Description("True when the request waits for the caller (or someone they stand in for) and they may approve it.")] bool CanDecide,
    bool CanRecall,
    DateTimeOffset UpdatedAt,
    uint Version);

/// <summary>Send a record for approval. <c>comment</c> is shown to the approvers.</summary>
public sealed record SubmitRequest(
    [property: ApiExample("approvals.demo_requests"), StringLength(ApprovalsDbContext.TypeLength)] string? RecordType,
    [property: ApiRecordReference(KindProperty = "recordType")] Guid? RecordId,
    [property: StringLength(ApprovalsDbContext.CommentLength)] string? Comment);

/// <summary>Approve or call back a request, with an optional comment.</summary>
public sealed record DecisionRequest([property: StringLength(ApprovalsDbContext.CommentLength)] string? Comment);

/// <summary>Reject a request: the body is required, with a comment saying why.</summary>
public sealed record RejectionRequest([property: ApiExample("The amount is over this month's budget."), StringLength(ApprovalsDbContext.CommentLength), Description("Why the request is rejected; shown to the sender. Required.")] string? Comment);

/// <summary>What a record's form shows about its approval: the latest request, and whether the caller may send it.</summary>
public sealed record RecordApprovalDto(RequestDto? Latest, bool CanSubmit, bool Locked);

internal static class RequestEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/requests", List)
            .WithName("approvals.requests.list")
            .WithSummary("Every approval request of the workspace, a page at a time (the list query contract); newest first.")
            .RequirePermission(ApprovalsPermissions.RequestsRead);

        group.MapGet("/inbox", Inbox)
            .WithName("approvals.inbox.list")
            .WithSummary("The requests waiting for the caller, or for someone the caller stands in for today, the longest waiting first, a page at a time (take at most 200, skip), narrowed by a word of search on the record or the sender. Only the caller's own work is ever listed.")
            .ProducesValidationProblem()
            .RequirePermission(ApprovalsPermissions.InboxRead);

        group.MapGet("/requests/{id:guid}", Get)
            .WithName("approvals.requests.get")
            .WithSummary("One request with its steps, the people asked, its history and what the caller may do now.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(ApprovalsPermissions.RequestsRead);

        group.MapGet("/inbox/{id:guid}", GetInInbox)
            .WithName("approvals.inbox.get")
            .WithSummary("One request that waits for the caller (or for someone the caller stands in for), as the inbox opens it; 404 for any other.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(ApprovalsPermissions.InboxRead);

        group.MapGet("/requests/for-record", ForRecord)
            .WithName("approvals.requests.forRecord")
            .WithSummary("The latest approval request of one record, as the record's form shows it, and whether the caller may send the record for approval.")
            .ProducesValidationProblem()
            .RequirePermission(ApprovalsPermissions.RequestsRead);

        group.MapPost("/requests", Submit)
            .WithName("approvals.requests.submit")
            .WithSummary("Send a record for approval: the first enabled rule it meets starts a request and the record is locked until it ends; with no such rule the record is approved at once. 403 when the caller may not change records of this kind.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(ApprovalsPermissions.RequestsSubmit);

        group.MapPost("/requests/{id:guid}/approve", Approve)
            .WithName("approvals.requests.approve")
            .WithSummary("Approve a request that waits for the caller: their step completes, or the next step starts, or the request is approved. 403 when it does not wait for the caller; 409 when it has already ended.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ActsOnAnotherPersonsRecord()
            .RequirePermission(ApprovalsPermissions.RequestsDecide);

        group.MapPost("/requests/{id:guid}/reject", Reject)
            .WithName("approvals.requests.reject")
            .WithSummary("Reject a request that waits for the caller, with a comment saying why: the request ends and the record is released to be changed and sent again.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ActsOnAnotherPersonsRecord()
            .RequirePermission(ApprovalsPermissions.RequestsDecide);

        group.MapPost("/requests/{id:guid}/recall", Recall)
            .WithName("approvals.requests.recall")
            .WithSummary("Call back one's own request while it waits: the request ends and the record is released. A request already called back is answered as it is (nothing more happens); one already approved or rejected answers 409. 403 for anyone but the submitter.")
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(ApprovalsPermissions.RequestsSubmit);
    }

    private static async Task<Results<Ok<ListPage<RequestRow>>, ProblemHttpResult>> List(ApprovalsDbContext db, ModuleCatalog catalog, [AsParameters] ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await PageAsync(db, catalog, RequestsList.Key, request, http, cancellationToken);
        return result.Problem is { } problem ? problem : TypedResults.Ok(result.ToPage(r => r));
    }

    /// <summary>A page of what waits for the caller.</summary>
    public sealed record InboxPage(IReadOnlyList<RequestRow> Items, int Total);

    private static async Task<Results<Ok<InboxPage>, ProblemHttpResult>> Inbox(
        int? take, int? skip, string? search, ApprovalsDbContext db, ApprovalEngine engine, ApprovableTypes types, StringCatalog strings, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var validator = new Validator(http);
        validator.Must(take is null or (>= 1 and <= 200), "take", "approvalsTake");
        validator.Must(skip is null or (>= 0 and <= 100_000), "skip", "approvalsSkip");
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var query = WaitingFor(db, user.UserId, await engine.StandingInForAsync(user.UserId, cancellationToken));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(r => EF.Functions.ILike(r.RecordTitleEn, pattern, "\\") || EF.Functions.ILike(r.RecordTitleAr, pattern, "\\")
                || EF.Functions.ILike(r.SubmittedByNameEn, pattern, "\\") || EF.Functions.ILike(r.SubmittedByNameAr, pattern, "\\"));
        }
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(r => r.SubmittedAt).ThenBy(r => r.Id).Skip(skip ?? 0).Take(take ?? 50).ToListAsync(cancellationToken);
        return TypedResults.Ok(new InboxPage([.. rows.Select(r => ToRow(r, types, strings, user))], total));
    }

    private static RequestRow ToRow(ApprovalRequest r, ApprovableTypes types, StringCatalog strings, ICurrentUser user)
    {
        var type = types.Find(r.RecordType);
        return new RequestRow(r.Id, r.RecordTitleEn, r.RecordTitleAr, r.RecordType, Rules.RuleEndpoints.Label(strings, type, r.RecordType, Languages.English), Rules.RuleEndpoints.Label(strings, type, r.RecordType, Languages.Arabic),
            Rules.RuleEndpoints.Dec(r.SubjectAmount), r.SubjectCurrency, r.Status, r.SubmittedByNameEn, r.SubmittedByNameAr, r.SubmittedAt, r.DecidedAt, r.RecordId, r.Version,
            r.Status == RequestStatus.Pending && r.SubmittedBy == user.UserId);
    }

    /// <summary>The requests waiting for <paramref name="me"/>: those with an open task of theirs, or of someone they stand in for today.</summary>
    internal static IQueryable<ApprovalRequest> WaitingFor(ApprovalsDbContext db, Guid me, IReadOnlyList<Guid> standingIn)
    {
        var people = standingIn.Append(me).ToList();
        return db.Requests.AsNoTracking().Where(r => r.Status == RequestStatus.Pending
            && db.Tasks.Any(t => t.RequestId == r.Id && t.Status == TaskStatuses.Open && people.Contains(t.UserId)));
    }

    /// <summary>One page of a requests list exactly as the endpoint serves it (reports print it too).</summary>
    internal static async Task<ListResult<RequestRow>> PageAsync(ApprovalsDbContext db, ModuleCatalog catalog, string key, ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var services = http.RequestServices;
        var user = services.GetRequiredService<ICurrentUser>();
        var result = await catalog.ListBinding<ApprovalRequest>(key).QueryAsync(db.Requests.AsNoTracking(), request, http, cancellationToken);
        if (result.Problem is not null)
        {
            return result.Map(_ => (RequestRow)null!);
        }
        var types = services.GetRequiredService<ApprovableTypes>();
        var strings = services.GetRequiredService<StringCatalog>();
        return result.Map(r => ToRow(r, types, strings, user));
    }

    private static async Task<Results<Ok<RequestDto>, ProblemHttpResult>> Get(Guid id, ApprovalsDbContext db, ApprovalEngine engine, ApprovableTypes types, StringCatalog strings, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var request = await db.Requests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        return request is null ? Problems.NotFound(http) : TypedResults.Ok(await ToDtoAsync(request, db, engine, types, strings, users, user, cancellationToken));
    }

    private static async Task<Results<Ok<RequestDto>, ProblemHttpResult>> GetInInbox(Guid id, ApprovalsDbContext db, ApprovalEngine engine, ApprovableTypes types, StringCatalog strings, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var request = await WaitingFor(db, user.UserId, await engine.StandingInForAsync(user.UserId, cancellationToken)).SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        return request is null ? Problems.NotFound(http) : TypedResults.Ok(await ToDtoAsync(request, db, engine, types, strings, users, user, cancellationToken));
    }

    private static async Task<Results<Ok<RecordApprovalDto>, ProblemHttpResult>> ForRecord(
        [Description("The kind of record, as <schema>.<table>, for example approvals.demo_requests.")] string? recordType, [Description("The record's id (a GUID).")] Guid? recordId, ApprovalsDbContext db, ApprovalEngine engine, ApprovableTypes types, StringCatalog strings, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var validator = new Validator(http).Required("recordType", recordType).Required("recordId", recordId);
        var type = recordType is null ? null : types.Find(recordType);
        if (recordType is not null)
        {
            validator.Must(type is not null, "recordType", "approvalsUnknownRecordType");
        }
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var latest = await db.Requests.AsNoTracking().Where(r => r.RecordType == recordType && r.RecordId == recordId).OrderByDescending(r => r.SubmittedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(cancellationToken);
        var dto = latest is null ? null : await ToDtoAsync(latest, db, engine, types, strings, users, user, cancellationToken);
        return TypedResults.Ok(new RecordApprovalDto(dto, user.Has(ApprovalsPermissions.RequestsSubmit) && user.Has(type!.SubmitPermission), latest?.Status == RequestStatus.Pending));
    }

    internal static async Task<RequestDto> ToDtoAsync(ApprovalRequest r, ApprovalsDbContext db, ApprovalEngine engine, ApprovableTypes types, StringCatalog strings, IUserDirectory users, ICurrentUser user, CancellationToken cancellationToken)
    {
        var steps = await db.RequestSteps.AsNoTracking().Where(s => s.RequestId == r.Id).OrderBy(s => s.Position).ToListAsync(cancellationToken);
        var tasks = await db.Tasks.AsNoTracking().Where(t => t.RequestId == r.Id).OrderBy(t => t.CreatedAt).ThenBy(t => t.Id).ToListAsync(cancellationToken);
        var events = await db.Events.AsNoTracking().Where(e => e.RequestId == r.Id).OrderBy(e => e.CreatedAt).ThenBy(e => e.Id).ToListAsync(cancellationToken);
        var ids = tasks.Select(t => t.UserId).Concat(tasks.Where(t => t.DecidedBy is not null).Select(t => t.DecidedBy!.Value))
            .Concat(events.Where(e => e.ActorId is not null).Select(e => e.ActorId!.Value)).Concat(events.Where(e => e.OnBehalfOf is not null).Select(e => e.OnBehalfOf!.Value)).Distinct().ToList();
        var people = await users.GetAsync(ids, cancellationToken);
        string? En(Guid? id) => id is { } g && people.TryGetValue(g, out var p) ? p.NameFor("en") : null;
        string? Ar(Guid? id) => id is { } g && people.TryGetValue(g, out var p) ? p.NameFor("ar") : null;
        var type = types.Find(r.RecordType);
        var standing = r.Status == RequestStatus.Pending ? await engine.StandingInForAsync(user.UserId, cancellationToken) : [];
        var canDecide = r.Status == RequestStatus.Pending && user.Has(ApprovalsPermissions.RequestsDecide)
            && tasks.Any(t => t.Status == TaskStatuses.Open && (t.UserId == user.UserId || standing.Contains(t.UserId)));
        return new RequestDto(
            r.Id, r.RecordType, Rules.RuleEndpoints.Label(strings, type, r.RecordType, Languages.English), Rules.RuleEndpoints.Label(strings, type, r.RecordType, Languages.Arabic),
            r.RecordId, r.RecordTitleEn, r.RecordTitleAr,
            type?.Route is { } route && user.Has(type.ReadPermission) ? route.Replace("{id}", r.RecordId.ToString(), StringComparison.Ordinal) : null,
            Rules.RuleEndpoints.Dec(r.SubjectAmount), r.SubjectCurrency, r.SubjectExchangeRate?.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture), Rules.RuleEndpoints.Dec(r.SubjectBaseAmount), r.SubjectBaseCurrency,
            r.Status, r.RuleId, r.RuleName, r.SubmittedBy, r.SubmittedByNameEn, r.SubmittedByNameAr, r.SubmittedAt, r.DecidedAt, r.SubmitComment, r.DecisionComment, r.CurrentPosition,
            [.. steps.Select(s => new StepDto(s.Position, s.StepName, s.Mode, s.Status,
                [.. tasks.Where(t => t.StepId == s.Id).Select(t => new TaskDto(t.Id, t.UserId, En(t.UserId) ?? "?", Ar(t.UserId) ?? "?", t.Status, t.DecidedAt, En(t.DecidedBy), Ar(t.DecidedBy), t.Comment))]))],
            [.. events.Select(e => new EventDto(e.Kind, En(e.ActorId), Ar(e.ActorId), En(e.OnBehalfOf), Ar(e.OnBehalfOf), e.StepPosition, e.Comment, e.CreatedAt))],
            canDecide, r.Status == RequestStatus.Pending && r.SubmittedBy == user.UserId && user.Has(ApprovalsPermissions.RequestsSubmit), r.UpdatedAt, r.Version);
    }

    private static async Task<Results<Created<RequestDto>, ProblemHttpResult>> Submit(
        SubmitRequest request, ApprovalEngine engine, ApprovalsDbContext db, ApprovableTypes types, StringCatalog strings, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var validator = new Validator(http).Required("recordType", request.RecordType).Required("recordId", request.RecordId);
        var type = request.RecordType is null ? null : types.Find(request.RecordType);
        if (request.RecordType is not null)
        {
            validator.Must(type is not null, "recordType", "approvalsUnknownRecordType");
        }
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        if (!user.Has(type!.SubmitPermission))
        {
            return Problems.Forbidden(http, "approvals.recordNotAllowed");
        }
        try
        {
            var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();
            var submitted = await engine.SubmitAsync(type.Key, request.RecordId!.Value, comment, cancellationToken);
            db.ChangeTracker.Clear();
            var made = await db.Requests.AsNoTracking().SingleAsync(r => r.Id == submitted.RequestId, cancellationToken);
            return TypedResults.Created($"/api/approvals/requests/{made.Id}", await ToDtoAsync(made, db, engine, types, strings, users, user, cancellationToken));
        }
        catch (ApprovalException ex)
        {
            return Map(ex, http);
        }
    }

    private static Task<Results<Ok<RequestDto>, ProblemHttpResult>> Approve(Guid id, DecisionRequest? body, ApprovalEngine engine, ApprovalsDbContext db, ApprovableTypes types, StringCatalog strings, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken) =>
        DecideAsync(id, http, db, engine, types, strings, users, user, () => engine.ApproveAsync(id, Clean(body?.Comment), cancellationToken), cancellationToken);

    private static async Task<Results<Ok<RequestDto>, ProblemHttpResult>> Reject(Guid id, RejectionRequest body, ApprovalEngine engine, ApprovalsDbContext db, ApprovableTypes types, StringCatalog strings, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var comment = Clean(body?.Comment);
        if (comment is null)
        {
            return new Validator(http).Add("comment", "approvalsRejectNeedsComment").ToResult();
        }
        return await DecideAsync(id, http, db, engine, types, strings, users, user, () => engine.RejectAsync(id, comment, cancellationToken), cancellationToken);
    }

    private static Task<Results<Ok<RequestDto>, ProblemHttpResult>> Recall(Guid id, DecisionRequest? body, ApprovalEngine engine, ApprovalsDbContext db, ApprovableTypes types, StringCatalog strings, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken) =>
        DecideAsync(id, http, db, engine, types, strings, users, user, () => engine.RecallAsync(id, Clean(body?.Comment), cancellationToken), cancellationToken);

    private static string? Clean(string? comment) => string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

    private static async Task<Results<Ok<RequestDto>, ProblemHttpResult>> DecideAsync(
        Guid id, HttpContext http, ApprovalsDbContext db, ApprovalEngine engine, ApprovableTypes types, StringCatalog strings, IUserDirectory users, ICurrentUser user,
        Func<Task<ApprovalRequest>> action, CancellationToken cancellationToken)
    {
        try
        {
            await action();
        }
        catch (ApprovalException ex)
        {
            return Map(ex, http);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone decided at the same moment: the request is as they left it.
            return Problems.Conflict(http, "approvals.changed");
        }
        db.ChangeTracker.Clear();
        var request = await db.Requests.AsNoTracking().SingleAsync(r => r.Id == id, cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(request, db, engine, types, strings, users, user, cancellationToken));
    }

    private static ProblemHttpResult Map(ApprovalException ex, HttpContext http) => ex.Code switch
    {
        "notFound" => Problems.NotFound(http),
        "notPending" => Problems.Conflict(http, "approvals.notPending"),
        "notApprover" => Problems.Forbidden(http, "approvals.notApprover"),
        "notSubmitter" => Problems.Forbidden(http, "approvals.notSubmitter"),
        "notSubmittable" => Problems.Conflict(http, "approvals.notSubmittable"),
        "alreadyPending" => Problems.Conflict(http, "approvals.alreadyPending"),
        "noApprover" => new Validator(http).Add("recordType", "approvalsNoApprover", ex.Message).ToResult(),
        _ => new Validator(http).Add("recordType", "approvalsUnknownRecordType").ToResult(),
    };
}
