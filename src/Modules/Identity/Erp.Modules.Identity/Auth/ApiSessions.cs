using Erp.Kernel.Security;
using Erp.Modules.Identity.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Identity.Auth;

/// <summary>The sessions behind API tokens (<see cref="IApiSessions"/>): rows of the sessions table like any other,
/// made for the signed-in user only, in the request's unit of work.</summary>
internal sealed class ApiSessions(IdentityDbContext db, ICurrentUser caller, TimeProvider time) : IApiSessions
{
    public async Task<IssuedSession> IssueForCallerAsync(DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var token = SessionTokens.Generate();
        var row = new Session
        {
            UserId = caller.UserId,
            TokenHash = SessionTokens.Hash(token),
            ExpiresAt = expiresAt,
            UserAgent = "API token",
        };
        db.Sessions.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        return new IssuedSession(row.Id, token);
    }

    public async Task<bool> EndAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return await db.Sessions.Where(s => s.Id == sessionId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken) > 0;
    }

    public async Task<IReadOnlySet<Guid>> LiveAsync(IReadOnlyCollection<Guid> sessionIds, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return (await db.Sessions.AsNoTracking().Where(s => sessionIds.Contains(s.Id) && s.RevokedAt == null && s.ExpiresAt > now)
            .Select(s => s.Id).ToListAsync(cancellationToken)).ToHashSet();
    }
}
