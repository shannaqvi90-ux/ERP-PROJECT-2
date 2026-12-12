using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using Erp.Kernel.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Erp.Kernel.Security;

public static class SessionAuthenticationDefaults
{
    public const string Scheme = "ErpSession";
    public const string CookieName = "erp_session";

    /// <summary>Header that unsafe cookie-authenticated requests must carry (CSRF defence).</summary>
    public const string RequestHeader = "X-Erp-Request";
}

public static class ErpClaims
{
    public const string TenantId = "erp:tenant";
    public const string UserId = "erp:user";
    public const string SessionId = "erp:session";
    public const string Permission = "erp:permission";
    public const string Language = "erp:language";
    public const string Email = "erp:email";
    public const string DisplayName = "erp:name";
    public const string ExpiresAt = "erp:expires";
}

/// <summary>A valid, unexpired, unrevoked session and what its user may do.</summary>
public sealed record ResolvedSession(
    Guid SessionId,
    Guid TenantId,
    Guid UserId,
    string Email,
    string DisplayName,
    string Language,
    DateTimeOffset ExpiresAt,
    IReadOnlyCollection<string> Permissions);

/// <summary>
/// Turns a session token into a tenant-bound principal. Implemented by the identity module. The
/// implementation must bind the scope's <see cref="Data.ErpDbSession"/> to the session's tenant
/// (and to nothing else): the tenant comes only from the session, never from anything the client
/// sends.
/// </summary>
public interface ISessionResolver
{
    Task<ResolvedSession?> ResolveAsync(byte[] tokenHash, CancellationToken cancellationToken);
}

/// <summary>Opaque session tokens: 256 random bits, only the SHA-256 hash is stored.</summary>
public static class SessionTokens
{
    public static string Generate() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>The secrets of API tokens start with this, so a request can tell, without a query, whether the session it
    /// presents can be an API token's (and so has a permission ceiling to read) or is an ordinary sign-in.</summary>
    public const string ApiPrefix = "erpt_";

    /// <summary>A secret for an API token's session: <see cref="ApiPrefix"/> and 38 random lower-case letters (about 178 bits),
    /// 43 characters in all. Lower case only, so the hint kept of it (its last four characters) has one shape: a list that shows
    /// the hint is searched and sorted like any other text, and a control value of the same shape is told apart from it by nothing.</summary>
    public static string GenerateApi() => ApiPrefix + RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz", 38);

    public static bool IsApi(string? token) => token is not null && token.StartsWith(ApiPrefix, StringComparison.Ordinal);

    public static byte[] Hash(string token) => SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(token));

    /// <summary>Tokens are 43 base64url characters; anything else is rejected before any lookup.</summary>
    public static bool LooksValid(string? token) =>
        token is { Length: 43 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>
/// Runs once a session token has resolved, inside the request's tenant-bound unit of work and
/// before any endpoint: a module sets what else the session is bound to (the tenancy module binds
/// the user's companies and working company). Returning false rejects the session.
/// </summary>
public interface ISessionScopeBinder
{
    Task<bool> BindAsync(ResolvedSession session, CancellationToken cancellationToken);
}

/// <summary>
/// Runs after every <see cref="ISessionScopeBinder"/>, once the session's scope (the working
/// company) is bound: returns the permissions the session holds in that scope, starting from
/// the permissions given (what the resolver found, then what earlier scopes returned).
/// The identity module adds what roles assigned in the working company grant: a role held only
/// in one company grants nothing while the user works in another.
/// </summary>
public interface ISessionPermissionScope
{
    Task<IReadOnlyCollection<string>> ScopeAsync(ResolvedSession session, IReadOnlyCollection<string> permissions, CancellationToken cancellationToken);
}

/// <summary>
/// The companies where the session's user holds a permission through a role assigned in that
/// company (roles held in the whole workspace are not counted here: they are the resolver's
/// <see cref="ResolvedSession.Permissions"/>). Implemented by the identity module. The kernel uses
/// it to authorise every request in the company of the record it touches: a role held only in
/// company X grants nothing on company Y's records, whichever company the user is working in
/// (critic p02 round 11).
/// </summary>
public interface ISessionCompanyGrants
{
    Task<IReadOnlyCollection<Guid>> CompaniesGrantingAsync(ResolvedSession session, string permission, CancellationToken cancellationToken);
}

/// <summary>
/// Where the signed-in user of the request holds a permission: in every company (a workspace-wide
/// role), or in the companies whose roles grant it. Screens use it to offer a change only where
/// the server will accept it (the company form of a company where the user only reads is shown
/// read-only). A request without a session holds nothing here.
/// </summary>
public interface ICompanyPermissions
{
    /// <summary>True when the user holds <paramref name="permission"/> in <paramref name="companyId"/>.</summary>
    Task<bool> HoldsAsync(string permission, Guid companyId, CancellationToken cancellationToken);

    /// <summary>Null when the user holds <paramref name="permission"/> in every company (a
    /// workspace-wide role); otherwise the companies whose roles grant it (possibly none).</summary>
    Task<IReadOnlySet<Guid>?> CompaniesAsync(string permission, CancellationToken cancellationToken);
}

/// <summary>The request's <see cref="ICompanyPermissions"/>, set by the session authentication
/// handler once the session has resolved.</summary>
internal sealed class SessionCompanyPermissions(IEnumerable<ISessionCompanyGrants> sources) : ICompanyPermissions
{
    private ResolvedSession? _session;
    private readonly Dictionary<string, IReadOnlySet<Guid>?> _cache = new(StringComparer.Ordinal);

    public void Set(ResolvedSession session)
    {
        if (_session is not null && _session.SessionId != session.SessionId)
        {
            throw new InvalidOperationException("The request's session is already set.");
        }
        _session = session;
    }

    public async Task<IReadOnlySet<Guid>?> CompaniesAsync(string permission, CancellationToken cancellationToken)
    {
        if (_session is not { } session)
        {
            return new HashSet<Guid>();
        }
        if (session.Permissions.Contains(permission))
        {
            return null;
        }
        if (!_cache.TryGetValue(permission, out var companies))
        {
            var found = new HashSet<Guid>();
            foreach (var source in sources)
            {
                found.UnionWith(await source.CompaniesGrantingAsync(session, permission, cancellationToken));
            }
            _cache[permission] = companies = found;
        }
        return companies;
    }

    public async Task<bool> HoldsAsync(string permission, Guid companyId, CancellationToken cancellationToken) =>
        await CompaniesAsync(permission, cancellationToken) is not { } companies || companies.Contains(companyId);
}

public sealed class SessionAuthenticationOptions : AuthenticationSchemeOptions;

/// <summary>Marks the request while the authentication handler resolves its session token. The
/// tenant-isolation gate uses it to prove that the reviewed cross-tenant session lookup runs only
/// there and never from an endpoint.</summary>
public static class SessionResolution
{
    public const string InProgressItem = "erp.session.resolving";

    public static bool IsInProgress(HttpContext? context) =>
        context?.Items.TryGetValue(InProgressItem, out var value) == true && value is true;
}

/// <summary>One way a request carries its session token to the API.</summary>
/// <param name="Name">Stable name the permissions gate uses to build a client for it.</param>
/// <param name="Read">The token the request carries this way, or null when it carries none.</param>
public sealed record SessionTokenCarrier(string Name, Func<HttpRequest, string?> Read);

/// <summary>
/// Every way a request may carry a session token, in the order they are read: the session
/// authentication handler reads tokens only through this list. The permissions gate (G2) runs its
/// deny-by-default and grant-exactly-one matrices once per carrier listed here and fails on a
/// carrier it has no client for, so a carrier added here is checked from the day it is added
/// (critic p00 round 9: a permission bypass for Bearer callers passed a gate that signed in only
/// with cookies).
/// </summary>
public static class SessionTokenCarriers
{
    public const string BearerName = "bearer";
    public const string CookieName = "cookie";

    /// <summary><c>Authorization: Bearer &lt;token&gt;</c> (API clients and integrations).</summary>
    public static SessionTokenCarrier Bearer { get; } = new(BearerName, request =>
    {
        var header = request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim() : null;
    });

    /// <summary>The <c>erp_session</c> cookie (the browser app).</summary>
    public static SessionTokenCarrier Cookie { get; } = new(CookieName, request =>
        request.Cookies.TryGetValue(SessionAuthenticationDefaults.CookieName, out var cookie) ? cookie : null);

    public static IReadOnlyList<SessionTokenCarrier> All { get; } = [Bearer, Cookie];

    /// <summary>The session token the request presents (the Bearer header wins over the cookie), or null.</summary>
    public static string? Read(HttpRequest request) => SessionAuthenticationHandler.ReadToken(request);
}

/// <summary>Reads the session token from the <c>erp_session</c> cookie or an
/// <c>Authorization: Bearer</c> header (API clients), and resolves it.</summary>
internal sealed class SessionAuthenticationHandler(
    IOptionsMonitor<SessionAuthenticationOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<SessionAuthenticationOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Path.StartsWithSegments("/api"))
        {
            return AuthenticateResult.NoResult();
        }
        var token = ReadToken(Request);
        if (token is null)
        {
            return AuthenticateResult.NoResult();
        }
        if (!SessionTokens.LooksValid(token))
        {
            return AuthenticateResult.Fail("Malformed session token.");
        }
        var resolver = Context.RequestServices.GetRequiredService<ISessionResolver>();
        ResolvedSession? session;
        // Marks the one place the reviewed session lookup may run (the isolation gate traces it).
        Context.Items[SessionResolution.InProgressItem] = true;
        try
        {
            session = await resolver.ResolveAsync(SessionTokens.Hash(token), Context.RequestAborted);
        }
        finally
        {
            Context.Items.Remove(SessionResolution.InProgressItem);
        }
        if (session is null)
        {
            return AuthenticateResult.Fail("Session expired, revoked or unknown.");
        }
        foreach (var binder in Context.RequestServices.GetServices<ISessionScopeBinder>())
        {
            if (!await binder.BindAsync(session, Context.RequestAborted))
            {
                return AuthenticateResult.Fail("The session's scope could not be bound.");
            }
        }

        var permissions = session.Permissions;
        foreach (var scope in Context.RequestServices.GetServices<ISessionPermissionScope>())
        {
            permissions = await scope.ScopeAsync(session, permissions, Context.RequestAborted);
        }

        // A module the tenant has off grants nothing: no menu entry, screen or command of it shows (p17).
        permissions = await Context.RequestServices.GetRequiredService<Modules.ModuleSwitchState>().AvailableAsync(permissions, Context.RequestAborted);

        // The endpoint's permission counts only in the companies where it is held (critic p02
        // round 11: a "Company manager" of the Dubai LLC, read-only in the JAFZA entity, changed the
        // JAFZA entity's trade licence and branches while working in Dubai). Held through a
        // workspace-wide role: every company of the scope. Otherwise only the companies whose roles
        // grant it: the kernel refuses every write of a company-owned row elsewhere, and a read-only
        // request sees no other company at all (row-level security is narrowed to them).
        var places = Context.RequestServices.GetRequiredService<SessionCompanyPermissions>();
        places.Set(session);
        if (Context.GetEndpoint()?.Metadata.GetMetadata<RequiresPermissionAttribute>() is { } required)
        {
            var companies = await places.CompaniesAsync(required.Permission, Context.RequestAborted);
            await Context.RequestServices.GetRequiredService<Data.ErpDbSession>()
                .LimitToPermissionAsync(companies, narrowScope: ReadOnlyRequests.Applies(Context), Context.RequestAborted);
        }

        var claims = new List<Claim>
        {
            new(ErpClaims.TenantId, session.TenantId.ToString()),
            new(ErpClaims.UserId, session.UserId.ToString()),
            new(ErpClaims.SessionId, session.SessionId.ToString()),
            new(ErpClaims.Language, session.Language),
            new(ErpClaims.Email, session.Email),
            new(ErpClaims.DisplayName, session.DisplayName),
            new(ErpClaims.ExpiresAt, session.ExpiresAt.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new(ClaimTypes.NameIdentifier, session.UserId.ToString()),
        };
        claims.AddRange(permissions.Distinct(StringComparer.Ordinal).Select(p => new Claim(ErpClaims.Permission, p)));
        var identity = new ClaimsIdentity(claims, Scheme.Name, ErpClaims.Email, ClaimTypes.Role);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    /// <summary>The token of the first carrier in <see cref="SessionTokenCarriers.All"/> that
    /// carries one (the Bearer header wins over the cookie). Nothing else is read.</summary>
    internal static string? ReadToken(HttpRequest request)
    {
        foreach (var carrier in SessionTokenCarriers.All)
        {
            if (carrier.Read(request) is { } token)
            {
                return token;
            }
        }
        return null;
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        await Problems.Write(Context, StatusCodes.Status401Unauthorized, "auth.required");
    }

    protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        await Problems.Write(Context, StatusCodes.Status403Forbidden, "auth.forbidden");
    }
}

public static class PrincipalExtensions
{
    public static bool HasPermission(this ClaimsPrincipal principal, string permission) =>
        principal.HasClaim(ErpClaims.Permission, permission);

    public static Guid? FindTenantId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(ErpClaims.TenantId), out var id) ? id : null;

    public static Guid? FindUserId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(ErpClaims.UserId), out var id) ? id : null;

    public static Guid? FindSessionId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(ErpClaims.SessionId), out var id) ? id : null;

    public static IReadOnlyList<string> Permissions(this ClaimsPrincipal principal) =>
        principal.FindAll(ErpClaims.Permission).Select(c => c.Value).Order(StringComparer.Ordinal).ToList();
}

/// <summary>The signed-in user of the current request.</summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    Guid TenantId { get; }
    Guid UserId { get; }
    Guid SessionId { get; }
    string Language { get; }
    bool Has(string permission);
    IReadOnlyList<string> Permissions { get; }
}

internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal Principal => accessor.HttpContext?.User ?? new ClaimsPrincipal();

    public bool IsAuthenticated => Principal.Identity?.IsAuthenticated == true;
    public Guid TenantId => Principal.FindTenantId() ?? throw new InvalidOperationException("No signed-in user.");
    public Guid UserId => Principal.FindUserId() ?? throw new InvalidOperationException("No signed-in user.");
    public Guid SessionId => Principal.FindSessionId() ?? throw new InvalidOperationException("No signed-in user.");
    public string Language => Principal.FindFirstValue(ErpClaims.Language) ?? "en";
    public bool Has(string permission) => Principal.HasPermission(permission);
    public IReadOnlyList<string> Permissions => Principal.Permissions();
}

/// <summary>Unsafe requests (POST, PUT, PATCH, DELETE) to the API must carry either the
/// <c>X-Erp-Request</c> header or an <c>Authorization</c> header. Browsers cannot add either to a
/// cross-site request without a CORS preflight, which the API never grants, so a forged form post
/// or image request cannot act with the user's cookie.</summary>
internal sealed class CsrfMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(request.Method) &&
            !HttpMethods.IsHead(request.Method) && !HttpMethods.IsOptions(request.Method) &&
            !request.Headers.ContainsKey(SessionAuthenticationDefaults.RequestHeader) &&
            !request.Headers.ContainsKey("Authorization"))
        {
            await Problems.Write(context, StatusCodes.Status400BadRequest, "request.missingRequestHeader");
            return;
        }
        await next(context);
    }
}
