using System.Text.Json.Serialization;
using Erp.Kernel.Data;
using Erp.Kernel.Hosting;
using Erp.Kernel.Http;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Erp.Modules.Tenancy.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Erp.Modules.Identity.Auth;

/// <summary>Sign-in. <c>NewPassword</c> changes the password as part of signing in: required when
/// the password is a one-time set-up code, and how a signed-in user changes their own password
/// (proving the current one).</summary>
/// <remarks>With <c>passkey</c> and no e-mail or password, the sign-in is with a passkey instead.</remarks>
public sealed record SignInRequest(string? Email, string? Password, string? Workspace, bool? IssueToken, string? NewPassword = null, PasskeyAssertion? Passkey = null);

/// <summary>A passkey's answer to the sign-in challenge (from <c>navigator.credentials.get()</c>),
/// every value base64url: the credential's id (rawId), response.clientDataJSON,
/// response.authenticatorData, response.signature and response.userHandle.</summary>
public sealed record PasskeyAssertion(string? CredentialId, string? ClientDataJson, string? AuthenticatorData, string? Signature, string? UserHandle);

/// <summary>What the sign-in screen needs to ask the device for a passkey: a fresh challenge
/// (base64url), the relying party id and how long to wait, in milliseconds.</summary>
public sealed record PasskeySignIn(string Challenge, string RpId, int Timeout);

/// <summary>The signed-in user as the shell shows them. <c>Numerals</c> is latn or arab: the digits
/// Arabic screens use. <c>DisplayNameAr</c>: the name in Arabic script, shown on Arabic screens
/// (null when the user has none; the shell then shows <c>DisplayName</c>). <c>Theme</c> (system, light,
/// dark or hc) and <c>Density</c> (compact or comfortable) are the look the user chose, null until they
/// have chosen one.</summary>
public sealed record SessionUser(Guid Id, string Email, string DisplayName, string Language, string Numerals, string? DisplayNameAr = null, string? Theme = null, string? Density = null);

public sealed record SessionTenant(Guid Id, string Code, string NameEn, string NameAr);

public sealed record SessionMenuItem(string Key, string LabelKey, string Path, string? Group);

/// <summary>Who is signed in, to which workspace, what they may do and what the shell shows.
/// <c>Permissions</c>: what every endpoint of this session checks (the working company's roles
/// included). <c>WorkspacePermissions</c>: what the user's roles grant in every company, which is
/// what changing a role, or giving a role in every company, needs (roles are defined for the whole
/// workspace), so screens offer those only within it.</summary>
public sealed record SessionResponse(
    bool Authenticated,
    SessionUser? User,
    SessionTenant? Tenant,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<SessionMenuItem> Menu,
    DateTimeOffset? ExpiresAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Token = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PasskeySignIn? Passkey = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? WorkspacePermissions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? ModulesOff = null)
{
    public static readonly SessionResponse Anonymous = new(false, null, null, [], [], null);
}

internal static class AuthEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapPost("/sign-in", SignIn)
            .WithName("auth.signIn")
            .WithSummary("Sign in with e-mail and password (or a one-time set-up code), or with a passkey (passkey, no e-mail or password: the device's answer to the challenge from GET /api/auth/session). Sets the session cookie; returns a bearer token too when issueToken is true. With newPassword it also changes the password; a set-up code answers 409 auth.passwordChangeRequired until one is given. After too many failed attempts at one address from one client, sign-in with that address from there answers 429 auth.signInPaused with pausedUntil and Retry-After, whether or not an account has the address, until the pause lifts or an administrator allows sign-in again. From a network address many clients share (a gateway or proxy), a browser that is not a known device of the account also gets sharedAddress true and a deviceCode (and the erp_pending cookie): once the user (POST /api/identity/me/devices/approve) or an administrator (POST /api/identity/users/{id}/devices/approve) enters that code, this browser signs in with its right password. Too many requests of any kind answer 429 request.tooMany.")
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(ErpPlatform.SignInRateLimit)
            .WithRateLimitClient(SignInRateLimit.ClientAsync)
            .AllowAnonymousReviewed("Signing in is how a session starts.");

        group.MapPost("/sign-out", SignOut)
            .WithName("auth.signOut")
            .WithSummary("Revoke the current session and clear the cookie.")
            .AllowAnonymousReviewed("Signing out must work even when the session has already expired; it only ever revokes the caller's own session.");

        group.MapGet("/session", GetSession)
            .WithName("auth.session")
            .WithSummary("The caller's session: user, workspace, permissions and menu, or authenticated = false with a fresh passkey sign-in challenge.")
            .AllowAnonymousReviewed("The sign-in screen asks whether a session exists; returns only the caller's own session.");
    }

    private static async Task<Results<Ok<SessionResponse>, ProblemHttpResult>> SignIn(
        SignInRequest request,
        SignInService signIn,
        SessionPayload payload,
        IOptions<AuthOptions> options,
        TimeProvider time,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        // A passkey signs in only when nothing of a password sign-in is given.
        var withPasskey = request.Passkey is not null && string.IsNullOrEmpty(request.Email) && string.IsNullOrEmpty(request.Password);
        SignInOutcome outcome;
        if (withPasskey)
        {
            var passkey = request.Passkey!;
            var check = new Validator(http)
                .Required("passkey.credentialId", passkey.CredentialId).MaxLength("passkey.credentialId", passkey.CredentialId, 1400)
                .Required("passkey.clientDataJson", passkey.ClientDataJson).MaxLength("passkey.clientDataJson", passkey.ClientDataJson, 5500)
                .Required("passkey.authenticatorData", passkey.AuthenticatorData).MaxLength("passkey.authenticatorData", passkey.AuthenticatorData, 2800)
                .Required("passkey.signature", passkey.Signature).MaxLength("passkey.signature", passkey.Signature, 1400)
                .Required("passkey.userHandle", passkey.UserHandle).MaxLength("passkey.userHandle", passkey.UserHandle, 100);
            if (!check.IsValid)
            {
                return check.ToResult();
            }
            outcome = await signIn.SignInWithPasskeyAsync(passkey, http, cancellationToken);
        }
        else
        {
            var validator = new Validator(http)
                .Required("email", request.Email).Email("email", request.Email?.Trim())
                .Required("password", request.Password).MaxLength("password", request.Password, 1024)
                .MaxLength("workspace", request.Workspace, 40)
                .MaxLength("newPassword", request.NewPassword, 1024);
            if (!validator.IsValid)
            {
                return validator.ToResult();
            }
            outcome = await signIn.SignInAsync(request.Email!.Trim(), request.Password!, string.IsNullOrEmpty(request.NewPassword) ? null : request.NewPassword,
                request.Workspace, http, cancellationToken);
        }
        switch (outcome)
        {
            case SignInOutcome.Succeeded success:
                http.Response.Cookies.Append(Kernel.Security.SessionAuthenticationDefaults.CookieName, success.Token, new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Strict,
                    Secure = options.Value.AlwaysSecureCookie || http.Request.IsHttps,
                    Path = "/",
                    Expires = success.ExpiresAt,
                    IsEssential = true,
                });
                var response = await payload.BuildForNewSessionAsync(success.TenantId, success.UserId, success.SessionId, success.ExpiresAt, cancellationToken);
                return TypedResults.Ok(request.IssueToken == true ? response with { Token = success.Token } : response);
            case SignInOutcome.PasswordChangeRequired change:
                // The step that finishes the first sign-in speaks the person's own language, not the
                // browser's: the answer's text is in it and names it, and the screen switches to it.
                var language = Kernel.Localization.Languages.IsSupported(change.Language) ? change.Language : Kernel.Localization.Languages.ForRequest(http);
                var changeProblem = Problems.Create(http, StatusCodes.Status409Conflict, "auth.passwordChangeRequired");
                changeProblem.Title = http.RequestServices.GetRequiredService<Kernel.Localization.StringCatalog>()
                    .Get("problem.auth.passwordChangeRequired", language);
                changeProblem.Extensions["language"] = language;
                return TypedResults.Problem(changeProblem);
            case SignInOutcome.NewPasswordInvalid invalid:
                return new Validator(http).Add("newPassword", invalid.Code, invalid.Args).ToResult();
            case SignInOutcome.Paused paused:
                // Too many failures at this address from this client: say so, and until when. The
                // same answer whether or not an account has the address (SignInService).
                var left = paused.Until - time.GetUtcNow();
                var minutes = Math.Max(1, (int)Math.Ceiling(left.TotalMinutes));
                var pause = Problems.Create(http, StatusCodes.Status429TooManyRequests, "auth.signInPaused", null, minutes);
                if (paused.DeviceCode is { } deviceCode)
                {
                    // An address many clients share: the failures may be anyone's behind it. The
                    // answer says so and gives this browser's device code, which the person (signed
                    // in on another device) or an administrator enters to let this browser in.
                    pause.Title = http.RequestServices.GetRequiredService<Kernel.Localization.StringCatalog>()
                        .Get("problem.auth.signInPausedShared", Kernel.Localization.Languages.ForRequest(http), minutes, deviceCode);
                    pause.Extensions["sharedAddress"] = true;
                    pause.Extensions["deviceCode"] = deviceCode;
                }
                var seconds = Math.Max(1, (int)Math.Ceiling(left.TotalSeconds));
                pause.Extensions["pausedUntil"] = paused.Until.ToUniversalTime();
                // Relative too, so a screen whose clock differs from the server's shows the right time.
                pause.Extensions["retryAfterSeconds"] = seconds;
                http.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                return TypedResults.Problem(pause);
            case SignInOutcome.ChooseWorkspace choose:
                var problem = Problems.Create(http, StatusCodes.Status409Conflict, "auth.chooseWorkspace");
                problem.Extensions["workspaces"] = choose.Workspaces;
                return TypedResults.Problem(problem);
            default:
                return Problems.Result(http, StatusCodes.Status401Unauthorized, withPasskey ? "auth.passkeyFailed" : "auth.signInFailed");
        }
    }

    private static async Task<NoContent> SignOut(HttpContext http, IdentityDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        if (http.User.FindSessionId() is { } sessionId)
        {
            var now = time.GetUtcNow();
            await db.Sessions.Where(s => s.Id == sessionId && s.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken);
        }
        http.Response.Cookies.Delete(Kernel.Security.SessionAuthenticationDefaults.CookieName, new CookieOptions { Path = "/", HttpOnly = true, SameSite = SameSiteMode.Strict });
        // Signing out ends the person's use of this browser: every cookie of the site goes, also
        // one a screen might have scoped to a path the signing-out document cannot see (the shell
        // forgets the ones it can see itself, kernel/deviceState). Storage is left to the shell,
        // which keeps the device's own settings (language, digits).
        http.Response.Headers["Clear-Site-Data"] = "\"cookies\"";
        return TypedResults.NoContent();
    }

    private static async Task<Ok<SessionResponse>> GetSession(HttpContext http, SessionPayload payload, Passkeys.PasskeyChallenges challenges, CancellationToken cancellationToken)
    {
        if (http.User.Identity?.IsAuthenticated != true || http.User.FindUserId() is not { } userId)
        {
            // Always 200, also for an expired, revoked, unknown or malformed session cookie: a
            // fresh visit logs no failed request. The cookie is left alone; the next sign-in
            // replaces it. The sign-in screen gets its passkey challenge with this answer, so a
            // device that holds a passkey can be asked as soon as the screen opens.
            return TypedResults.Ok(SessionResponse.Anonymous with
            {
                Passkey = new PasskeySignIn(Passkeys.WebAuthn.ToBase64Url(challenges.Issue(Passkeys.PasskeyChallenges.Purpose.SignIn)), challenges.RpId(http), challenges.TimeoutMilliseconds),
            });
        }
        var expires = long.TryParse(http.User.FindFirst(ErpClaims.ExpiresAt)?.Value, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : (DateTimeOffset?)null;
        return TypedResults.Ok(await payload.BuildAsync(userId, expires, http.User.Permissions(), cancellationToken));
    }
}

/// <summary>Builds the session payload for a user of the tenant the unit of work is bound to.</summary>
internal sealed class SessionPayload(IdentityDbContext db, ITenantDirectory tenants, ShellMenu menu, SessionGrants grants, IServiceProvider services)
{
    /// <summary>The payload of the request's own session: its permissions are the ones every
    /// endpoint of this request checks (the working company's included).</summary>
    public Task<SessionResponse> BuildAsync(Guid userId, DateTimeOffset? expiresAt, IReadOnlyCollection<string> permissions, CancellationToken cancellationToken) =>
        BuildCoreAsync(userId, expiresAt, permissions, cancellationToken);

    /// <summary>
    /// The payload of a session just signed in to: the same steps the next request's
    /// authentication takes (the session's scope bound, then the permissions of the working
    /// company), so the first screen shows exactly what the user may do there. They run in a
    /// fresh service scope with its own unit of work bound to the new session's tenant and user:
    /// a request that arrived with another valid session has already bound that session's
    /// company and branch scope (set once per request), which must neither be widened nor
    /// reused for the new session.
    /// </summary>
    public async Task<SessionResponse> BuildForNewSessionAsync(Guid tenantId, Guid userId, Guid sessionId, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        await using var fresh = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        var provider = fresh.ServiceProvider;
        var unit = provider.GetRequiredService<ErpDbSession>();
        unit.CorrelationId = services.GetRequiredService<ErpDbSession>().CorrelationId;
        // Reads only; the scope's transaction is rolled back when it is disposed.
        await unit.BeginAsync(tenantId, userId, ErpDbSession.UserActorKind, cancellationToken);
        var grants = provider.GetRequiredService<SessionGrants>();
        var (found, held) = await grants.ReadAsync(userId, cancellationToken);
        var user = found ?? throw new InvalidOperationException("The signed-in user is not in the session's workspace.");
        var resolved = new ResolvedSession(sessionId, tenantId, userId, user.Email, user.DisplayName, user.Language, expiresAt, held.Everywhere.ToList());
        foreach (var binder in provider.GetServices<ISessionScopeBinder>())
        {
            await binder.BindAsync(resolved, cancellationToken);
        }
        IReadOnlyCollection<string> permissions = resolved.Permissions;
        foreach (var scope in provider.GetServices<ISessionPermissionScope>())
        {
            permissions = await scope.ScopeAsync(resolved, permissions, cancellationToken);
        }
        // A module the workspace has off grants nothing (p17).
        permissions = await provider.GetRequiredService<ModuleSwitchState>().AvailableAsync(permissions, cancellationToken);
        return await provider.GetRequiredService<SessionPayload>().BuildCoreAsync(userId, expiresAt, permissions, cancellationToken);
    }

    private async Task<SessionResponse> BuildCoreAsync(Guid userId, DateTimeOffset? expiresAt, IReadOnlyCollection<string> held, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new SessionUser(u.Id, u.Email, u.DisplayName, u.Language, u.Numerals, u.DisplayNameAr, u.Theme, u.Density))
            .SingleAsync(cancellationToken);
        var tenant = await tenants.GetCurrentAsync(cancellationToken)
                     ?? throw new InvalidOperationException("The session's tenant is not active.");
        var permissions = held.ToHashSet(StringComparer.Ordinal);
        // Workspace-wide roles grant these everywhere; never more than the session itself holds.
        var everywhere = (await grants.LoadAsync(userId, cancellationToken)).Everywhere.Where(permissions.Contains).Order(StringComparer.Ordinal).ToList();
        return new SessionResponse(
            true,
            user,
            new SessionTenant(tenant.Id, tenant.Code, tenant.NameEn, tenant.NameAr),
            permissions.Order(StringComparer.Ordinal).ToList(),
            menu.For(permissions).Select(m => new SessionMenuItem(m.Key, m.LabelKey, m.Path, m.Group)).ToList(),
            expiresAt,
            WorkspacePermissions: everywhere,
            // The switchable modules the workspace has off (p17): the shell answers their screens' addresses as an unknown page.
            // Absent when none is off.
            ModulesOff: await services.GetRequiredService<ModuleSwitchState>().OffModulesAsync(cancellationToken) is { Count: > 0 } off ? off : null);
    }
}
