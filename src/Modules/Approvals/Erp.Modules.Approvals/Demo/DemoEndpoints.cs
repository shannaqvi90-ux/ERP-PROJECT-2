using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Erp.Kernel.Hosting;
using Erp.Kernel.Http;
using Erp.Kernel.Lists;
using Erp.Kernel.Modules;
using Erp.Kernel.Money;
using Erp.Kernel.Security;
using Erp.Modules.Approvals.Contracts;
using Erp.Modules.Approvals.Engine;
using Erp.Modules.Currency.Contracts;
using Erp.Modules.Identity.Contracts;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Validator = Erp.Kernel.Http.Validator;

namespace Erp.Modules.Approvals.Demo;

/// <summary>A row of the demo purchase requests list (its keys are the list's column keys: <c>demoTitle</c>, <c>demoStatus</c>, <c>demoTotal</c>, <c>demoCurrency</c>).</summary>
public sealed record DemoRow(Guid Id, string DemoTitle, string DemoStatus, string DemoTotal, string DemoCurrency, DateTimeOffset CreatedAt, uint Version, bool Locked);

/// <summary>A demo purchase request as its form shows it. The amount is kept with its currency, the rate used and the amount in the base currency.</summary>
public sealed record DemoDto(
    Guid Id,
    string Title,
    string? Note,
    string Amount,
    string Currency,
    string ExchangeRate,
    string BaseAmount,
    string BaseCurrency,
    string Status,
    Guid RequestedBy,
    string RequestedByNameEn,
    string RequestedByNameAr,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    uint Version,
    [property: Description("True while the request waits for approval: it cannot be changed or deleted.")] bool Locked,
    [property: Description("True when the caller may change it now: they may update demo requests and it is a draft or was rejected.")] bool CanUpdate);

/// <summary>Add or change a demo purchase request. A change needs the version read; a request that waits for approval cannot be changed (409 approvals.locked).</summary>
public sealed record SaveDemoRequest(
    [property: ApiExample("Office chairs"), StringLength(ApprovalsDbContext.TitleLength)] string? Title,
    [property: StringLength(ApprovalsDbContext.NoteLength)] string? Note,
    [property: ApiExample("7500"), Description("In its currency, at most the currency's decimals.")] decimal? Amount,
    [property: ApiExample("AED"), StringLength(3, MinimumLength = 3)] string? Currency,
    uint? Version);

internal static class DemoEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/demo", List)
            .WithName("approvals.demo.list")
            .WithSummary("The demo purchase requests, a page at a time (the list query contract); newest first.")
            .RequirePermission(ApprovalsPermissions.DemoRead);

        group.MapGet("/demo/{id:guid}", Get)
            .WithName("approvals.demo.get")
            .WithSummary("One demo purchase request.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .RequirePermission(ApprovalsPermissions.DemoRead);

        group.MapPost("/demo", Create)
            .WithName("approvals.demo.create")
            .WithSummary("Add a demo purchase request (a draft). Its amount in another currency is converted at the workspace's rate of the day; 400 when there is none.")
            .ProducesValidationProblem()
            .RequirePermission(ApprovalsPermissions.DemoCreate);

        group.MapPut("/demo/{id:guid}", Update)
            .WithName("approvals.demo.update")
            .WithSummary("Change a demo purchase request that is a draft or was rejected. 409 approvals.locked while it waits for approval, approvals.notEditable once approved.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(ApprovalsPermissions.DemoUpdate);

        group.MapDelete("/demo/{id:guid}", Delete)
            .WithName("approvals.demo.delete")
            .WithSummary("Delete a demo purchase request that is a draft. 409 approvals.locked while it waits for approval.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(ApprovalsPermissions.DemoUpdate);
    }

    private static async Task<Results<Ok<ListPage<DemoRow>>, ProblemHttpResult>> List(
        ApprovalsDbContext db, ModuleCatalog catalog, [AsParameters] ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await PageAsync(db, catalog, request, http, cancellationToken);
        return result.Problem is { } problem ? problem : TypedResults.Ok(result.ToPage(r => r));
    }

    internal static async Task<ListResult<DemoRow>> PageAsync(ApprovalsDbContext db, ModuleCatalog catalog, ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await catalog.ListBinding<DemoRequest>(DemoList.Key).QueryAsync(db.DemoRequests.AsNoTracking(), request, http, cancellationToken);
        return result.Problem is not null ? result.Map(_ => (DemoRow)null!)
            : result.Map(d => new DemoRow(d.Id, d.Title, d.Status, Dec(d.Total.Amount), d.Total.Currency, d.CreatedAt, d.Version, d.Status == DemoStatuses.Pending));
    }

    private static string Dec(decimal value) => value.ToString("0.##########", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<DemoDto> ToDtoAsync(DemoRequest d, IUserDirectory users, ICurrentUser user, CancellationToken cancellationToken)
    {
        var who = (await users.GetAsync([d.RequestedBy], cancellationToken)).GetValueOrDefault(d.RequestedBy);
        return new DemoDto(d.Id, d.Title, d.Note, Dec(d.Total.Amount), d.Total.Currency, d.Total.ExchangeRate.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture),
            Dec(d.Total.BaseAmount), d.Total.BaseCurrency, d.Status, d.RequestedBy, who?.NameFor("en") ?? "?", who?.NameFor("ar") ?? "?", d.CreatedAt, d.UpdatedAt, d.Version,
            d.Status == DemoStatuses.Pending, user.Has(ApprovalsPermissions.DemoUpdate) && DemoStatuses.IsEditable(d.Status));
    }

    private static async Task<Results<Ok<DemoDto>, ProblemHttpResult>> Get(Guid id, ApprovalsDbContext db, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var d = await db.DemoRequests.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return d is null ? Problems.NotFound(http) : TypedResults.Ok(await ToDtoAsync(d, users, user, cancellationToken));
    }

    private sealed record Built(Money? Total, Validator Validator);

    private static async Task<Built> BuildAsync(SaveDemoRequest request, ICompanyDirectory companies, IExchangeRates rates, TimeProvider clock, HttpContext http, bool updating, CancellationToken cancellationToken)
    {
        var title = request.Title?.Trim();
        var validator = new Validator(http).Required("title", title).Required("amount", request.Amount).Required("currency", request.Currency);
        if (updating)
        {
            validator.Required("version", request.Version);
        }
        if (request.Currency is not null)
        {
            validator.Must(CurrencyCode.IsKnown(request.Currency), "currency", "approvalsCurrencyUnknown");
        }
        if (request.Amount is { } amount)
        {
            validator.Must(amount >= 0 && amount <= Money.MaxAmount, "amount", "approvalsAmountRange");
        }
        if (!validator.IsValid)
        {
            return new Built(null, validator);
        }
        var currency = new CurrencyCode(request.Currency!);
        if (Money.RoundToMinorUnits(request.Amount!.Value, currency) != request.Amount.Value)
        {
            return new Built(null, validator.Add("amount", "approvalsAmountDecimals", currency.MinorUnits));
        }
        var working = await companies.GetWorkingAsync(cancellationToken);
        var baseCurrency = new CurrencyCode(working?.BaseCurrency is { } code && CurrencyCode.IsKnown(code) ? code : CurrencyCode.Aed.Code);
        decimal rate = 1m;
        if (currency != baseCurrency)
        {
            var found = await rates.FindAsync(currency, baseCurrency, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime), RateLookupRule.LatestWithinLimit, cancellationToken);
            if (found.Found is null)
            {
                return new Built(null, validator.Add("currency", "approvalsRateMissing", currency.Code, baseCurrency.Code));
            }
            rate = found.Found.Rate;
        }
        return new Built(Money.Create(request.Amount.Value, currency, rate, baseCurrency).State(), validator);
    }

    private static async Task<Results<Created<DemoDto>, ProblemHttpResult>> Create(
        SaveDemoRequest request, ApprovalsDbContext db, ICompanyDirectory companies, IExchangeRates rates, TimeProvider clock, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var built = await BuildAsync(request, companies, rates, clock, http, false, cancellationToken);
        if (!built.Validator.IsValid)
        {
            return built.Validator.ToResult();
        }
        var d = new DemoRequest { Title = request.Title!.Trim(), Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(), Total = built.Total!.Value, RequestedBy = user.UserId };
        db.DemoRequests.Add(d);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/approvals/demo/{d.Id}", await ToDtoAsync(d, users, user, cancellationToken));
    }

    private static async Task<Results<Ok<DemoDto>, ProblemHttpResult>> Update(
        Guid id, SaveDemoRequest request, ApprovalsDbContext db, ICompanyDirectory companies, IExchangeRates rates, TimeProvider clock, IApprovals approvals, IUserDirectory users, ICurrentUser user, HttpContext http, CancellationToken cancellationToken)
    {
        var d = await db.DemoRequests.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (d is null)
        {
            return Problems.NotFound(http);
        }
        // The lock: a record waiting for approval is not changed (the approvals contract, checked here as every module must).
        if (await approvals.IsLockedAsync(DemoRequest.RecordType, id, cancellationToken) || d.Status == DemoStatuses.Pending)
        {
            return Problems.Conflict(http, "approvals.locked");
        }
        if (!DemoStatuses.IsEditable(d.Status))
        {
            return Problems.Conflict(http, "approvals.notEditable");
        }
        var built = await BuildAsync(request, companies, rates, clock, http, true, cancellationToken);
        if (!built.Validator.IsValid)
        {
            return built.Validator.ToResult();
        }
        db.Entry(d).Property(x => x.Version).OriginalValue = request.Version!.Value;
        d.Title = request.Title!.Trim();
        d.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        d.Total = built.Total!.Value;
        db.Entry(d).Property(x => x.UpdatedAt).IsModified = true;
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(await ToDtoAsync(d, users, user, cancellationToken));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> Delete(Guid id, ApprovalsDbContext db, IApprovals approvals, HttpContext http, CancellationToken cancellationToken)
    {
        var d = await db.DemoRequests.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (d is null)
        {
            return Problems.NotFound(http);
        }
        if (await approvals.IsLockedAsync(DemoRequest.RecordType, id, cancellationToken) || d.Status == DemoStatuses.Pending)
        {
            return Problems.Conflict(http, "approvals.locked");
        }
        if (d.Status != DemoStatuses.Draft)
        {
            return Problems.Conflict(http, "approvals.notEditable");
        }
        db.DemoRequests.Remove(d);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }
}

/// <summary>The demo kind's side of the approvals contract: its facts for routing and its status after each outcome.</summary>
internal sealed class DemoRequestRecords(ApprovalsDbContext db) : IApprovableRecords
{
    public async Task<ApprovableRecord?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        var d = await db.DemoRequests.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        return d is null ? null : new ApprovableRecord(d.Id, d.Title, d.Title, d.Total, DemoStatuses.IsEditable(d.Status));
    }

    public async Task ApplyOutcomeAsync(Guid id, ApprovalOutcome outcome, CancellationToken cancellationToken)
    {
        var d = await db.DemoRequests.SingleAsync(x => x.Id == id, cancellationToken);
        d.Status = outcome switch
        {
            ApprovalOutcome.Pending => DemoStatuses.Pending,
            ApprovalOutcome.Approved => DemoStatuses.Approved,
            ApprovalOutcome.Rejected => DemoStatuses.Rejected,
            _ => DemoStatuses.Draft,
        };
        db.Entry(d).Property(x => x.UpdatedAt).IsModified = true;
        await db.SaveChangesAsync(cancellationToken);
    }
}
