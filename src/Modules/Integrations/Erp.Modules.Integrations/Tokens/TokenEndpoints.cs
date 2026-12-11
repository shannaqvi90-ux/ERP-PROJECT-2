using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Erp.Kernel.Hosting;
using Erp.Kernel.Http;
using Erp.Kernel.Lists;
using Erp.Kernel.Localization;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Identity.Contracts;
using Erp.Modules.Integrations.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Validator = Erp.Kernel.Http.Validator;

namespace Erp.Modules.Integrations.Tokens;

/// <summary>Where an API token stands.</summary>
public static class TokenState
{
    public const string Active = "active";
    public const string Revoked = "revoked";
    public const string Expired = "expired";

    /// <summary>Its session ended: its maker's password was changed or reset, they were signed out everywhere or deactivated.</summary>
    public const string Ended = "ended";
}

/// <summary>A row of the API tokens list.</summary>
public sealed record TokenRow(
    Guid Id,
    string TokenName,
    string TokenHint,
    [property: Description("active, revoked, expired or ended (its maker's sessions were ended).")] string State,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt,
    int PermissionCount,
    DateTimeOffset CreatedAt,
    uint Version,
    bool CanRevoke);

/// <summary>An API token as its form shows it (never the secret).</summary>
public sealed record TokenDto(
    Guid Id,
    string TokenName,
    string TokenHint,
    string State,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt,
    [property: Description("Who made it: every call acts as this user, with no more than the permissions below.")] Guid UserId,
    string? UserName,
    IReadOnlyList<string> Permissions,
    DateTimeOffset CreatedAt,
    uint Version,
    bool CanRevoke);

/// <summary>A new API token. The secret is in the answer to this request only: it cannot be read again.</summary>
public sealed record CreatedTokenDto(
    Guid Id,
    string TokenName,
    string TokenHint,
    string State,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt,
    Guid UserId,
    string? UserName,
    IReadOnlyList<string> Permissions,
    DateTimeOffset CreatedAt,
    uint Version,
    bool CanRevoke,
    [property: Description("The secret. Send it as Authorization: Bearer <secret>. Shown once.")] string Secret)
{
    public static CreatedTokenDto Of(TokenDto t, string secret) =>
        new(t.Id, t.TokenName, t.TokenHint, t.State, t.ExpiresAt, t.RevokedAt, t.UserId, t.UserName, t.Permissions, t.CreatedAt, t.Version, t.CanRevoke, secret);
}

/// <summary>Make an API token.</summary>
public sealed record CreateTokenRequest(
    [property: ApiExample("Warehouse sync"), StringLength(IntegrationsDbContext.NameLength), RegularExpression(@"^\S(.*\S)?$"), Description("What the token is for, unique in the workspace; no blank at either end.")] string? TokenName,
    [property: ApiItemExample("integrations.tokens.create"), Description("The permissions the token holds, for example [\"contacts.contacts.read\"]: at least one, each one the caller holds too (GET /api/integrations/tokens/permissions lists them).")] IReadOnlyList<string>? Permissions,
    [property: ApiExample("90"), Range(1, TokenEndpoints.MaxDays), Description("How many days it works, 1 to 365 (90 when left out).")] int? ExpiresInDays);

/// <summary>A permission the caller may give a token.</summary>
public sealed record GrantablePermissionDto(string Key, string Module, string Label, string ModuleLabel, string Resource, string Action, string ResourceLabel);

internal static class TokenEndpoints
{
    public const int MaxDays = 365;
    public const int DefaultDays = 90;
    public const int MaxPermissions = 200;

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/tokens", List)
            .WithName("integrations.tokens.list")
            .WithSummary("The workspace's API tokens, a page at a time: word search on the name, filters, sort and paging (the list query contract); newest first. Never shows a secret.")
            .RequirePermission(IntegrationsPermissions.TokensRead);

        group.MapGet("/tokens/permissions", Grantable)
            .WithName("integrations.tokens.permissions")
            .WithSummary("The permissions the caller may give a new API token: the ones the caller holds, with their names in the caller's language.")
            .RequirePermission(IntegrationsPermissions.TokensCreate);

        group.MapGet("/tokens/{id:guid}", Get)
            .WithName("integrations.tokens.get")
            .WithSummary("One API token with the permissions it holds and who made it. Never shows the secret.")
            .RequirePermission(IntegrationsPermissions.TokensRead);

        group.MapPost("/tokens", Create)
            .WithName("integrations.tokens.create")
            .WithSummary("Make an API token for an integration: a secret that acts as the caller with some of the caller's own permissions, until it ends or is revoked. The secret is in this answer only. An API token cannot make another.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(IntegrationsPermissions.TokensCreate);

        group.MapPost("/tokens/{id:guid}/revoke", Revoke)
            .WithName("integrations.tokens.revoke")
            .WithSummary("Revoke an API token: its secret stops working at once. The record stays, as revoked.")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .RequirePermission(IntegrationsPermissions.TokensRevoke);
    }

    private static async Task<Results<Ok<ListPage<TokenRow>>, ProblemHttpResult>> List(
        IntegrationsDbContext db, ModuleCatalog catalog, [AsParameters] ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await PageAsync(db, catalog, request, http, cancellationToken);
        return result.Problem is { } problem ? problem : TypedResults.Ok(result.ToPage(r => r));
    }

    internal static async Task<ListResult<TokenRow>> PageAsync(IntegrationsDbContext db, ModuleCatalog catalog, ListRequest request, HttpContext http, CancellationToken cancellationToken)
    {
        var result = await catalog.ListBinding<ApiToken>(IntegrationsLists.Tokens).QueryAsync(db.Tokens.AsNoTracking(), request, http, cancellationToken);
        if (result.Problem is not null)
        {
            return result.Map(_ => (TokenRow)null!);
        }
        var services = http.RequestServices;
        var live = await services.GetRequiredService<IApiSessions>().LiveAsync(result.Rows.Select(t => t.SessionId).ToList(), cancellationToken);
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var current = services.GetRequiredService<ICurrentUser>();
        var canRevoke = current.Has(IntegrationsPermissions.TokensRevoke);
        return result.Map(t => new TokenRow(t.Id, t.Name, t.TokenHint, StateOf(t, live, now), t.ExpiresAt, t.RevokedAt, t.Permissions.Length, t.CreatedAt, t.Version,
            canRevoke && t.RevokedAt is null && t.Permissions.All(current.Has)));
    }

    internal static string StateOf(ApiToken t, IReadOnlySet<Guid> live, DateTimeOffset now) =>
        t.RevokedAt is not null ? TokenState.Revoked : t.ExpiresAt <= now ? TokenState.Expired : !live.Contains(t.SessionId) ? TokenState.Ended : TokenState.Active;

    private static async Task<TokenDto> ToDtoAsync(ApiToken t, HttpContext http, CancellationToken cancellationToken)
    {
        var services = http.RequestServices;
        var live = await services.GetRequiredService<IApiSessions>().LiveAsync([t.SessionId], cancellationToken);
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var names = await services.GetRequiredService<IUserDirectory>().GetAsync([t.UserId], cancellationToken);
        var language = Languages.ForRequest(http);
        var state = StateOf(t, live, now);
        return new TokenDto(t.Id, t.Name, t.TokenHint, state, t.ExpiresAt, t.RevokedAt, t.UserId, names.TryGetValue(t.UserId, out var user) ? user.NameFor(language) : null,
            t.Permissions.Order(StringComparer.Ordinal).ToList(), t.CreatedAt, t.Version, t.RevokedAt is null && services.GetRequiredService<ICurrentUser>() is var current && current.Has(IntegrationsPermissions.TokensRevoke) && t.Permissions.All(current.Has));
    }

    private static async Task<Results<Ok<TokenDto>, ProblemHttpResult>> Get(Guid id, IntegrationsDbContext db, HttpContext http, CancellationToken cancellationToken)
    {
        var token = await db.Tokens.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        return token is null ? Problems.NotFound(http) : TypedResults.Ok(await ToDtoAsync(token, http, cancellationToken));
    }

    private static Ok<List<GrantablePermissionDto>> Grantable(ModuleCatalog catalog, StringCatalog strings, ICurrentUser user, HttpContext http)
    {
        var language = Languages.ForRequest(http);
        return TypedResults.Ok(catalog.Permissions
            .Where(p => user.Has(p.Key))
            .Select(p =>
            {
                var label = strings.Get(p.LabelKey, language);
                var resourceKey = $"resource.{p.Module}.{p.Resource}";
                return new GrantablePermissionDto(p.Key, p.Module, label, strings.Get($"module.{p.Module}", language), p.Resource, p.Action,
                    strings.Contains(resourceKey) ? strings.Get(resourceKey, language) : label);
            })
            .OrderBy(p => p.Module, StringComparer.Ordinal).ThenBy(p => p.Key, StringComparer.Ordinal)
            .ToList());
    }

    private static async Task<Results<Created<CreatedTokenDto>, ProblemHttpResult>> Create(
        CreateTokenRequest request, IntegrationsDbContext db, ModuleCatalog catalog, ICurrentUser user, ApiTokenScope scope, IApiSessions sessions, TimeProvider time,
        HttpContext http, CancellationToken cancellationToken)
    {
        if (scope.CurrentTokenSession is not null)
        {
            // A token that could make tokens would outlive its own revocation.
            return Problems.Forbidden(http, "integrations.tokenCannotMakeTokens");
        }
        var name = request.TokenName?.Trim();
        var permissions = request.Permissions?.Distinct(StringComparer.Ordinal).ToList();
        var validator = new Validator(http).Required("tokenName", name).MaxLength("tokenName", name, IntegrationsDbContext.NameLength)
            .Must(permissions is { Count: > 0 }, "permissions", "integrationsTokenPermissionsNeeded");
        if (permissions is not null)
        {
            validator.Must(permissions.Count <= MaxPermissions, "permissions", "integrationsTokenPermissionsTooMany", MaxPermissions);
            validator.Must(permissions.All(catalog.IsPermission), "permissions", "unknownIds");
        }
        validator.Must(request.ExpiresInDays is null or (>= 1 and <= MaxDays), "expiresInDays", "integrationsTokenDays", MaxDays);
        if (validator.IsValid && permissions!.Any(p => !user.Has(p)))
        {
            // Nobody gives a token what they do not hold themselves.
            return Problems.Forbidden(http, "integrations.permissionNotHeld");
        }
        if (validator.IsValid && await db.Tokens.AnyAsync(t => t.Name == name, cancellationToken))
        {
            validator.Add("tokenName", "integrationsTokenNameTaken");
        }
        if (!validator.IsValid)
        {
            return validator.ToResult();
        }
        var expiresAt = time.GetUtcNow().AddDays(request.ExpiresInDays ?? DefaultDays);
        var issued = await sessions.IssueForCallerAsync(expiresAt, cancellationToken);
        var token = new ApiToken
        {
            Name = name!,
            UserId = user.UserId,
            SessionId = issued.SessionId,
            Permissions = permissions!.Order(StringComparer.Ordinal).ToArray(),
            ExpiresAt = expiresAt,
            TokenHint = issued.Token[^4..],
        };
        db.Tokens.Add(token);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Created($"/api/integrations/tokens/{token.Id}", CreatedTokenDto.Of(await ToDtoAsync(token, http, cancellationToken), issued.Token));
    }

    private static async Task<Results<Ok<TokenDto>, ProblemHttpResult>> Revoke(Guid id, IntegrationsDbContext db, IApiSessions sessions, ICurrentUser user, TimeProvider time, HttpContext http, CancellationToken cancellationToken)
    {
        var token = await db.Tokens.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (token is null)
        {
            return Problems.NotFound(http);
        }
        if (token.Permissions.Any(p => !user.Has(p)))
        {
            // Nobody acts on a token that grants more than they hold themselves.
            return Problems.Forbidden(http, "integrations.tokenGrantsMore");
        }
        // A token that is already revoked answers as it is (like a job's cancel), so a repeated revoke is safe.
        if (token.RevokedAt is null)
        {
            token.RevokedAt = time.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
            await sessions.EndAsync(token.SessionId, cancellationToken);
        }
        return TypedResults.Ok(await ToDtoAsync(token, http, cancellationToken));
    }
}
