using Erp.Kernel.Lists;
using Microsoft.AspNetCore.Http;

namespace Erp.Modules.Identity.Contracts;

public static class IdentityPermissions
{
    public const string UsersRead = "identity.users.read";
    public const string UsersCreate = "identity.users.create";
    public const string UsersUpdate = "identity.users.update";
    public const string UsersResetPassword = "identity.users.resetPassword";
    public const string UsersDelete = "identity.users.delete";
    public const string SignInsRead = "identity.signIns.read";
    public const string RolesRead = "identity.roles.read";
    public const string RolesCreate = "identity.roles.create";
    public const string RolesUpdate = "identity.roles.update";
    public const string RolesDelete = "identity.roles.delete";
    public const string ProfileUpdate = "identity.profile.update";

    public static readonly IReadOnlyList<string> All =
    [
        UsersRead, UsersCreate, UsersUpdate, UsersResetPassword, UsersDelete, SignInsRead, RolesRead, RolesCreate, RolesUpdate, RolesDelete, ProfileUpdate,
    ];
}

/// <summary>Keys of identity's registered lists other modules may name.</summary>
public static class IdentityLists
{
    /// <summary>The users list; its binding can serve another module's list of users.</summary>
    public const string Users = "identity.users";
}

/// <summary>Display facts about users other modules may show (for example "changed by").</summary>
/// <param name="DisplayNameAr">The name in Arabic script, when the user has one: what Arabic screens
/// and documents show in place of <paramref name="DisplayName"/>.</param>
/// <param name="Language">The language the user works in (<c>en</c> or <c>ar</c>): what messages to them are written in.</param>
public sealed record UserSummary(Guid Id, string DisplayName, string Email, string? DisplayNameAr = null, string Language = "en")
{
    /// <summary>The name in the language asked for: the Arabic name on Arabic screens and documents when given.</summary>
    public string NameFor(string language) => language == "ar" && !string.IsNullOrWhiteSpace(DisplayNameAr) ? DisplayNameAr : DisplayName;
}

/// <summary>A role as other modules show it.</summary>
public sealed record RoleSummary(Guid Id, string NameEn, string NameAr)
{
    public string NameFor(string language) => language == "ar" && !string.IsNullOrWhiteSpace(NameAr) ? NameAr : NameEn;
}

/// <summary>A page of users (newest first) and how many match in all.</summary>
public sealed record UserSummaryPage(IReadOnlyList<UserSummary> Items, int Total);

/// <summary>Reads users of the current tenant. Other modules use this instead of identity tables.</summary>
public interface IUserDirectory
{
    Task<IReadOnlyDictionary<Guid, UserSummary>> GetAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);

    /// <summary>Users whose name (English or Arabic) or e-mail contains <paramref name="search"/> (all when empty).
    /// With a text: a name equal to it first, then names that start with it, then the rest; each group by name in
    /// <paramref name="language"/> ("ar" orders by the Arabic name; Arabic letter forms, diacritics and tatweel do not matter).</summary>
    Task<UserSummaryPage> SearchAsync(string? search, int skip, int take, CancellationToken cancellationToken, string? language = null);

    /// <summary>The permissions the user's roles grant (empty for a user without roles or one
    /// that does not exist). Another module that lets one user act on another (company access)
    /// compares them with the caller's: nobody acts on a user who holds more than they do.</summary>
    Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The active users who hold the role (a role held in every company, directly), by name. Another module that
    /// routes work to "everyone in a role" (an approval step) resolves it with this.</summary>
    Task<IReadOnlyList<UserSummary>> GetUsersInRoleAsync(Guid roleId, CancellationToken cancellationToken);

    /// <summary>The roles of the workspace by id (names in both languages), for the ids that exist.</summary>
    Task<IReadOnlyDictionary<Guid, RoleSummary>> GetRolesAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken cancellationToken);

    /// <summary>The roles whose name (English or Arabic) contains <paramref name="search"/> (all when empty), by name.</summary>
    Task<IReadOnlyList<RoleSummary>> SearchRolesAsync(string? search, int take, CancellationToken cancellationToken);

    /// <summary>The ids of the roles the user holds in every company.</summary>
    Task<IReadOnlyList<Guid>> GetRoleIdsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The user with this e-mail (case-insensitive), or null.</summary>
    Task<UserSummary?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>One page of users for another module's list that identity's users serve
    /// (registered with <c>module.List(definition, servedBy: "identity.users")</c>): the list query
    /// contract (search, filter, sort, keyset or offset paging, grouping) over the current tenant's
    /// users, or the 400 problem naming the parameter to correct.</summary>
    Task<ListResult<UserSummary>> QueryListAsync(string listKey, ListRequest request, HttpContext http, CancellationToken cancellationToken);
}

/// <summary>A session made for an API token: its id and the secret (shown once; only its hash is kept).</summary>
public sealed record IssuedSession(Guid SessionId, string Token);

/// <summary>
/// Long-lived sessions for the signed-in user's own API tokens (the integrations module keeps the token's
/// name and permissions; the secret is an ordinary session token, so every request that carries it is
/// resolved, scoped to the workspace and company and denied when the user is deactivated exactly as a
/// browser session is). Only the caller's own sessions can be made.
/// </summary>
public interface IApiSessions
{
    /// <summary>Make a session of the signed-in user that lasts until <paramref name="expiresAt"/>.</summary>
    Task<IssuedSession> IssueForCallerAsync(DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <summary>End a session of this workspace now. False when it does not exist or had ended.</summary>
    Task<bool> EndAsync(Guid sessionId, CancellationToken cancellationToken);

    /// <summary>Which of the sessions are still valid (not ended, not expired).</summary>
    Task<IReadOnlySet<Guid>> LiveAsync(IReadOnlyCollection<Guid> sessionIds, CancellationToken cancellationToken);
}
