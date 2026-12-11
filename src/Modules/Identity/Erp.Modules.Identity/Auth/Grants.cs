using Erp.Kernel.Data;
using Erp.Kernel.Modules;
using Erp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Identity.Auth;

/// <summary>
/// What a user's roles grant, and where: <see cref="Everywhere"/> from roles assigned in the whole
/// workspace, <see cref="ByCompany"/> from roles assigned in one company. Limited to permissions
/// that still exist in the catalogue. <see cref="Hidden"/> counts company assignments the reader
/// cannot see (companies outside their scope): what those grant is unknown to them.
/// </summary>
internal sealed class UserGrants
{
    public UserGrants(HashSet<string> everywhere, Dictionary<Guid, HashSet<string>> byCompany, int hidden)
    {
        Everywhere = everywhere;
        ByCompany = byCompany;
        Hidden = hidden;
    }

    public IReadOnlySet<string> Everywhere { get; }

    public IReadOnlyDictionary<Guid, HashSet<string>> ByCompany { get; }

    public int Hidden { get; }

    /// <summary>The permissions held while working in <paramref name="companyId"/>.</summary>
    public IReadOnlySet<string> In(Guid? companyId)
    {
        if (companyId is not { } id || !ByCompany.TryGetValue(id, out var there) || there.Count == 0)
        {
            return Everywhere;
        }
        var all = new HashSet<string>(Everywhere, StringComparer.Ordinal);
        all.UnionWith(there);
        return all;
    }

    /// <summary>Every permission held in at least one company.</summary>
    public IReadOnlySet<string> Anywhere()
    {
        var all = new HashSet<string>(Everywhere, StringComparer.Ordinal);
        foreach (var there in ByCompany.Values)
        {
            all.UnionWith(there);
        }
        return all;
    }

    /// <summary>True when this user holds <paramref name="permission"/> wherever
    /// <paramref name="companyId"/> says (null: in every company).</summary>
    public bool Covers(string permission, Guid? companyId) =>
        Everywhere.Contains(permission) || (companyId is { } id && ByCompany.TryGetValue(id, out var there) && there.Contains(permission));

    /// <summary>True when everything <paramref name="other"/> holds, this user holds in the same
    /// place or everywhere, and nothing of <paramref name="other"/>'s is out of sight.</summary>
    public bool CoversAll(UserGrants other) =>
        other.Hidden == 0 &&
        other.Everywhere.All(p => Covers(p, null)) &&
        other.ByCompany.All(company => company.Value.All(p => Covers(p, company.Key)));

    /// <summary>True when this user holds every one of <paramref name="permissions"/> where they apply.</summary>
    public bool CoversAll(IEnumerable<string> permissions, Guid? companyId) => permissions.All(p => Covers(p, companyId));
}

internal static class GrantQueries
{
    /// <summary>
    /// The user's grants as the current unit of work sees them. With <paramref name="ownRows"/>
    /// (the signed-in user reading their own grants) every company assignment counts: the user's
    /// own rows are readable outside their company scope. Otherwise company assignments outside
    /// the scope are counted in <see cref="UserGrants.Hidden"/>.
    /// </summary>
    public static async Task<UserGrants> ForUserAsync(IdentityDbContext db, Guid userId, ModuleCatalog catalog, bool ownRows, CancellationToken cancellationToken)
    {
        var everywhere = await (
                from userRole in db.UserRoles
                where userRole.UserId == userId
                join role in db.Roles on userRole.RoleId equals role.Id
                select role.Permissions)
            .ToListAsync(cancellationToken);
        var companyRoles = ownRows
            ? db.UserCompanyRoles.IgnoreQueryFilters([ModuleDbContext.CompanyFilterName])
            : db.UserCompanyRoles;
        var inCompanies = await (
                from userRole in companyRoles
                where userRole.UserId == userId
                join role in db.Roles on userRole.RoleId equals role.Id
                select new { userRole.CompanyId, role.Permissions })
            .ToListAsync(cancellationToken);
        var hidden = 0;
        if (!ownRows)
        {
            var total = await db.Users.Where(u => u.Id == userId).Select(u => u.CompanyRoleCount).SingleOrDefaultAsync(cancellationToken);
            hidden = Math.Max(0, total - inCompanies.Count);
        }
        var byCompany = inCompanies.GroupBy(x => x.CompanyId)
            .ToDictionary(g => g.Key, g => g.SelectMany(x => x.Permissions).Where(catalog.IsPermission).ToHashSet(StringComparer.Ordinal));
        return new UserGrants(everywhere.SelectMany(p => p).Where(catalog.IsPermission).ToHashSet(StringComparer.Ordinal), byCompany, hidden);
    }

    /// <summary>The signed-in caller's own grants (every company).</summary>
    public static Task<UserGrants> ForCallerAsync(IdentityDbContext db, ICurrentUser caller, ModuleCatalog catalog, CancellationToken cancellationToken) =>
        ForUserAsync(db, caller.UserId, catalog, ownRows: true, cancellationToken);
}

/// <summary>
/// The permissions of the signed-in session: what workspace-wide roles grant (found by the session
/// resolver) plus what the roles assigned in the working company grant, once the session's company
/// scope is bound. A role held only in company X grants nothing while the user works in company Y.
/// </summary>
/// <remarks>
/// Every signed-in request reads these, so the user and every role they hold (workspace-wide and
/// per company) come back in one statement on the request's unit of work (decision
/// p03-identity-session-grants-one-statement): the session lookup's cost per request is the same
/// with roles per company as without. Row-level security applies as to any query of the request;
/// the tenant is also named in the statement (the second layer the EF Core tenant filter gives
/// elsewhere). The user's own company assignments are readable before the company scope is bound
/// (the table's policy lets a session read its own rows), as for <see cref="GrantQueries"/> with
/// own rows.
/// </remarks>
internal sealed class SessionGrants(ErpDbSession session, ModuleCatalog catalog, ICompanyContext scope) : ISessionPermissionScope, ISessionCompanyGrants, ISessionPrefetch
{
    /// <summary>The user and every role they hold, workspace-wide (company null) or in one company.</summary>
    internal const string Statement = """
        SELECT u.email, u.display_name, u.language, u.is_active, g.company_id, g.permissions
          FROM identity.users u
          LEFT JOIN LATERAL (
                SELECT NULL::uuid AS company_id, r.permissions
                  FROM identity.user_roles ur
                  JOIN identity.roles r ON r.tenant_id = ur.tenant_id AND r.id = ur.role_id
                 WHERE ur.tenant_id = u.tenant_id AND ur.user_id = u.id
                UNION ALL
                SELECT ucr.company_id, r.permissions
                  FROM identity.user_company_roles ucr
                  JOIN identity.roles r ON r.tenant_id = ucr.tenant_id AND r.id = ucr.role_id
                 WHERE ucr.tenant_id = u.tenant_id AND ucr.user_id = u.id) g ON true
         WHERE u.tenant_id = @tenant AND u.id = @user
        """;

    /// <summary>The signed-in user as the session needs them.</summary>
    internal sealed record SessionUser(string Email, string DisplayName, string Language, bool IsActive);

    private UserGrants? _grants;
    private SessionUser? _user;
    private Guid _userId;
    private Guid _prefetchUser;

    /// <summary>The user (null when there is no such user in the bound tenant) and their own grants
    /// (every company), read once per unit of work.</summary>
    public async Task<(SessionUser? User, UserGrants Grants)> ReadAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (_grants is null || _userId != userId)
        {
            var tenantId = session.TenantId;
            await using var command = new NpgsqlCommand(Statement, session.Connection, session.Transaction);
            command.Parameters.AddWithValue("tenant", tenantId);
            command.Parameters.AddWithValue("user", userId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await ParseAsync(reader, userId, cancellationToken);
        }
        return (_user, _grants!);
    }

    NpgsqlBatchCommand? ISessionPrefetch.Command(Guid tenantId, Guid userId)
    {
        _prefetchUser = userId;
        var command = new NpgsqlBatchCommand(Statement);
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("user", userId);
        return command;
    }

    /// <summary>The rows of <see cref="Statement"/> sent with the tenant binding; read once per unit of work.</summary>
    async Task ISessionPrefetch.ReadAsync(NpgsqlDataReader reader, CancellationToken cancellationToken) =>
        await ParseAsync(reader, null, cancellationToken);

    private async Task ParseAsync(NpgsqlDataReader reader, Guid? userId, CancellationToken cancellationToken)
    {
        var everywhere = new HashSet<string>(StringComparer.Ordinal);
        var byCompany = new Dictionary<Guid, HashSet<string>>();
        SessionUser? user = null;
        while (await reader.ReadAsync(cancellationToken))
        {
            user ??= new SessionUser(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetBoolean(3));
            if (reader.IsDBNull(5))
            {
                continue;
            }
            var into = everywhere;
            if (!reader.IsDBNull(4))
            {
                var company = reader.GetGuid(4);
                if (!byCompany.TryGetValue(company, out into))
                {
                    byCompany[company] = into = new HashSet<string>(StringComparer.Ordinal);
                }
            }
            foreach (var permission in reader.GetFieldValue<string[]>(5))
            {
                if (catalog.IsPermission(permission))
                {
                    into.Add(permission);
                }
            }
        }
        _grants = new UserGrants(everywhere, byCompany, hidden: 0);
        _user = user;
        _userId = userId ?? _prefetchUser;
    }

    /// <summary>The user's own grants (every company).</summary>
    public async Task<UserGrants> LoadAsync(Guid userId, CancellationToken cancellationToken) =>
        (await ReadAsync(userId, cancellationToken)).Grants;

    /// <summary>The companies whose roles (assigned in that company) grant <paramref name="permission"/>
    /// to the session's user: where the kernel lets a request with that permission act.</summary>
    public async Task<IReadOnlyCollection<Guid>> CompaniesGrantingAsync(ResolvedSession session, string permission, CancellationToken cancellationToken)
    {
        var grants = await LoadAsync(session.UserId, cancellationToken);
        return grants.ByCompany.Where(c => c.Value.Contains(permission)).Select(c => c.Key).ToList();
    }

    public async Task<IReadOnlyCollection<string>> ScopeAsync(ResolvedSession session, IReadOnlyCollection<string> permissions, CancellationToken cancellationToken)
    {
        var grants = await LoadAsync(session.UserId, cancellationToken);
        if (scope.ActiveCompanyId is not { } company || !grants.ByCompany.TryGetValue(company, out var there) || there.Count == 0)
        {
            return permissions;
        }
        return permissions.Concat(there).Distinct(StringComparer.Ordinal).ToList();
    }
}
