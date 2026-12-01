using Erp.Kernel.Data;
using Erp.Kernel.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Erp.Modules.Integrations.Tokens;

/// <summary>
/// Narrows an API token's session to the permissions the token was made with. A token's secret is a
/// session of its maker (identity's table), so everything that applies to a session applies to it: the
/// user must be active, the workspace not suspended, the company scope the user's. What the token adds is
/// a ceiling: of the permissions the user holds in the working company, the request keeps only those the
/// token lists, so granting a token a permission the user loses later grants nothing.
/// The user's tokens are read in the same round trip that binds the workspace (<see cref="ISessionPrefetch"/>),
/// so an ordinary session pays no extra trip.
/// </summary>
internal sealed class ApiTokenScope(IntegrationsDbContext db) : ISessionPrefetch, ISessionPermissionScope
{
    private Dictionary<Guid, string[]>? _tokens;

    /// <summary>The token the request is signed in with, or null for an ordinary session.</summary>
    public Guid? CurrentTokenSession { get; private set; }

    NpgsqlBatchCommand ISessionPrefetch.Command(Guid tenantId, Guid userId)
    {
        var command = new NpgsqlBatchCommand("SELECT session_id, permissions FROM integrations.api_tokens WHERE tenant_id = @tenant AND user_id = @user AND revoked_at IS NULL");
        command.Parameters.AddWithValue("tenant", tenantId);
        command.Parameters.AddWithValue("user", userId);
        return command;
    }

    async Task ISessionPrefetch.ReadAsync(NpgsqlDataReader reader, CancellationToken cancellationToken)
    {
        var tokens = new Dictionary<Guid, string[]>();
        while (await reader.ReadAsync(cancellationToken))
        {
            tokens[reader.GetGuid(0)] = reader.GetFieldValue<string[]>(1);
        }
        _tokens = tokens;
    }

    public async Task<IReadOnlyCollection<string>> ScopeAsync(ResolvedSession resolved, IReadOnlyCollection<string> permissions, CancellationToken cancellationToken)
    {
        if (_tokens is null)
        {
            // Not read with the session (a caller that bound the workspace itself): read them now.
            _tokens = await db.Tokens.AsNoTracking().Where(t => t.UserId == resolved.UserId && t.RevokedAt == null)
                .ToDictionaryAsync(t => t.SessionId, t => t.Permissions, cancellationToken);
        }
        if (!_tokens.TryGetValue(resolved.SessionId, out var allowed))
        {
            return permissions;
        }
        CurrentTokenSession = resolved.SessionId;
        var held = allowed.ToHashSet(StringComparer.Ordinal);
        return permissions.Where(held.Contains).ToList();
    }
}
