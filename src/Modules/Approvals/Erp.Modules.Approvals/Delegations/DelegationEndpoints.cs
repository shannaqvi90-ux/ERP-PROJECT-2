using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Erp.Kernel.Hosting;
using Erp.Kernel.Http;
using Erp.Kernel.Lists;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Approvals.Contracts;
using Erp.Modules.Approvals.Rules;
using Erp.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Validator = Erp.Kernel.Http.Validator;

namespace Erp.Modules.Approvals.Delegations;

/// <summary>A row of the stand-ins list (its keys are the list's column keys: <c>fromUser</c>, <c>toUser</c>, <c>startsOn</c>, <c>endsOn</c>, <c>isEnabled</c>).</summary>
public sealed record DelegationRow(
    Guid Id,
    Guid FromUser,
    string FromUserName,
    Guid ToUser,
    string ToUserName,
    [property: Description("The stand-in's sign-in address, only for a caller who may read people (identity.users.read); otherwise null.")] string? ToUserEmail,
    DateOnly StartsOn,
    DateOnly EndsOn,
    bool IsEnabled,
    [property: Description("True while it applies: switched on and today is within its dates.")] bool IsActive,
    string? DelegationNote,
    DateTimeOffset UpdatedAt,
    uint Version,
    [property: Description("True when the caller gave it (only the person who is away changes it).")] bool CanUpdate);

/// <summary>The colleague who stands in, named by their id in a nested object (never as a field of the request itself: a request names no other user as the subject of what it does).</summary>
public sealed record DelegateRef(Guid? Id);

/// <summary>Hand one's approvals to the colleague <c>delegate</c> from <c>startsOn</c> to <c>endsOn</c> (at most a year). The person who stands in sees the waiting requests in their inbox and may decide them; the history says on whose behalf.</summary>
public sealed record SaveDelegationRequest(
    [property: Description("The colleague who stands in, as the colleague picker gives it.")] DelegateRef? Delegate,
    [property: ApiExample("2030-01-01")] DateOnly? StartsOn,
    [property: ApiExample("2030-01-08")] DateOnly? EndsOn,
    bool? IsEnabled,
    [property: StringLength(ApprovalsDbContext.NoteLength)] string? Note,
    uint? Version);

internal static class DelegationEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/delegations", List)
            .WithName("approvals.delegations.list")
            .WithSummary("Who stands in for whom, a page at a time (the list query contract); the latest start first. Everyone who may read approvals sees who covers whom; only the person who is away changes theirs.")
            .RequirePermission(ApprovalsPermissions.DelegationsRead);

        group.MapGet("/delegations/{id:guid}", Get)
            .WithName("approvals.delegations.get")
            .WithSummary("One stand-in.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(ApprovalsPermissions.DelegationsRead);

        group.MapPost("/delegations", Create)
            .WithName("approvals.delegations.create")
            .WithSummary("Hand the caller's approvals to a colleague while away.")
            .ProducesValidationProblem()
            .RequirePermission(ApprovalsPermissions.DelegationsManage);

        group.MapPut("/delegations/{id:guid}", Update)
            .WithName("approvals.delegations.update")
            .WithSummary("Change or switch off a stand-in the caller gave. The version is the one read.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(ApprovalsPermissions.DelegationsManage);

        group.MapGet("/delegations/colleagues", Colleagues)
            .WithName("approvals.delegations.colleagues")
            .WithSummary("Colleagues who can stand in, found by name, or also by e-mail for a caller who may read people (the first 20; the caller is left out). Their addresses are shown only to a caller who may read people.")
            .RequirePermission(ApprovalsPermissions.DelegationsManage);
    }

    private static async Task<Results<Ok<ListPage<DelegationRow>>, ProblemHttpResult>> List(
        ApprovalsDbContext db, ModuleCatalog catalog, [AsParameters] ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await PageAsync(db, catalog, request, http, cancellationToken);
        return result.Problem is { } problem ? problem : TypedResults.Ok(result.ToPage(r => r));
    }

    internal static async Task<ListResult<DelegationRow>> PageAsync(ApprovalsDbContext db, ModuleCatalog catalog, ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var services = http.RequestServices;
        var user = services.GetRequiredService<ICurrentUser>();
        var me = user.UserId;
        var result = await catalog.ListBinding<ApprovalDelegation>(DelegationsList.Key)
            .QueryAsync(db.Delegations.AsNoTracking(), request, http, cancellationToken);
        if (result.Problem is not null)
        {
            return result.Map(_ => (DelegationRow)null!);
        }
        var directory = services.GetRequiredService<IUserDirectory>();
        var people = await directory.GetAsync([.. result.Rows.SelectMany(d => new[] { d.FromUserId, d.ToUserId }).Distinct()], cancellationToken);
        var today = Today(services);
        return result.Map(d => ToRow(d, people, user, today));
    }

    private static DateOnly Today(IServiceProvider services) => DateOnly.FromDateTime(services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime);

    private static string NameOf(IReadOnlyDictionary<Guid, UserSummary> people, Guid id, string language) => people.TryGetValue(id, out var p) ? p.NameFor(language) : "?";

    private static DelegationRow ToRow(ApprovalDelegation d, IReadOnlyDictionary<Guid, UserSummary> people, ICurrentUser user, DateOnly today) =>
        new(d.Id, d.FromUserId, NameOf(people, d.FromUserId, user.Language), d.ToUserId, NameOf(people, d.ToUserId, user.Language), people.TryGetValue(d.ToUserId, out var toUser) ? PeopleShown.EmailFor(user, toUser) : null, d.StartsOn, d.EndsOn, d.IsEnabled,
            d.IsEnabled && d.StartsOn <= today && d.EndsOn >= today, d.Note, d.UpdatedAt, d.Version, d.FromUserId == user.UserId);

    private static async Task<Results<Ok<DelegationRow>, ProblemHttpResult>> Get(Guid id, ApprovalsDbContext db, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var me = user.UserId;
        var d = await db.Delegations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return d is null ? Problems.NotFound(http) : TypedResults.Ok(await RowAsync(d, users, user, http, cancellationToken));
    }

    private static async Task<DelegationRow> RowAsync(ApprovalDelegation d, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken) =>
        ToRow(d, await users.GetAsync([d.FromUserId, d.ToUserId], cancellationToken), user, Today(http.RequestServices));

    private static async Task<(Validator Validator, Guid? To)> CheckAsync(SaveDelegationRequest request, ICurrentUser user, IUserDirectory users, HttpContext http, bool creating, CancellationToken cancellationToken)
    {
        var validator = new Validator(http).Must(request.Delegate is not null, "delegate", "required").Required("startsOn", request.StartsOn).Required("endsOn", request.EndsOn).Required("isEnabled", request.IsEnabled);
        Guid? to = request.Delegate?.Id;
        if (request.Delegate is not null)
        {
            validator.Required("delegate.id", request.Delegate.Id);
        }
        if (to is { } wanted)
        {
            validator.Must(wanted != user.UserId, "delegate.id", "approvalsDelegateSelf");
            validator.Must((await users.GetAsync([wanted], cancellationToken)).ContainsKey(wanted), "delegate.id", "approvalsDelegateUnknown");
        }
        if (request.StartsOn is { } start && request.EndsOn is { } end)
        {
            validator.Must(end >= start, "endsOn", "approvalsDelegateDates");
            validator.Must(end.DayNumber - start.DayNumber <= 366, "endsOn", "approvalsDelegateTooLong");
            if (creating)
            {
                validator.Must(end >= Today(http.RequestServices), "endsOn", "approvalsDelegatePast");
            }
        }
        return (validator, to);
    }

    private static async Task<Results<Created<DelegationRow>, ProblemHttpResult>> Create(
        SaveDelegationRequest request, ApprovalsDbContext db, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var (validator, to) = await CheckAsync(request, user, users, http, true, cancellationToken);
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var d = new ApprovalDelegation
        {
            FromUserId = user.UserId,
            ToUserId = to!.Value,
            StartsOn = request.StartsOn!.Value,
            EndsOn = request.EndsOn!.Value,
            IsEnabled = request.IsEnabled!.Value,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
        };
        db.Delegations.Add(d);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/approvals/delegations/{d.Id}", await RowAsync(d, users, user, http, cancellationToken));
    }

    private static async Task<Results<Ok<DelegationRow>, ProblemHttpResult>> Update(
        Guid id, SaveDelegationRequest request, ApprovalsDbContext db, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var me = user.UserId;
        var d = await db.Delegations.SingleOrDefaultAsync(x => x.Id == id && x.FromUserId == me, cancellationToken);
        if (d is null)
        {
            return Problems.NotFound(http);
        }
        var (validator, to) = await CheckAsync(request, user, users, http, false, cancellationToken);
        validator.Required("version", request.Version);
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        db.Entry(d).Property(x => x.Version).OriginalValue = request.Version!.Value;
        d.ToUserId = to!.Value;
        d.StartsOn = request.StartsOn!.Value;
        d.EndsOn = request.EndsOn!.Value;
        d.IsEnabled = request.IsEnabled!.Value;
        d.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        db.Entry(d).Property(x => x.UpdatedAt).IsModified = true;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await RowAsync(d, users, user, http, cancellationToken));
    }

    private static async Task<Ok<IReadOnlyList<ApproverDto>>> Colleagues(string? search, IUserDirectory users, ICurrentUser user, CancellationToken cancellationToken)
    {
        var term = search?.Trim();
        if (term is { Length: > 100 })
        {
            term = term[..100];
        }
        var page = await users.SearchAsync(term, 0, 21, cancellationToken);
        return TypedResults.Ok<IReadOnlyList<ApproverDto>>([.. page.Items.Where(u => u.Id != user.UserId).Take(20).Where(u => PeopleShown.Findable(user, u, term)).Select(u => new ApproverDto("user", u.Id, u.DisplayName, u.NameFor("ar"), PeopleShown.EmailFor(user, u)))]);
    }
}
