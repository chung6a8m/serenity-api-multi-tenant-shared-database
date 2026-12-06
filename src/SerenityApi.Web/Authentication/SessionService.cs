using Microsoft.EntityFrameworkCore;

namespace SerenityApi.Authentication;

public sealed class SessionService(AuthDbContext database, TimeProvider clock)
{
    internal Task<SessionInfo[]> ListAsync(string subject, long revision, Guid current, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var active = database.TokenFamilies.Where(family => family.Subject == subject && family.SecurityRevision == revision &&
                family.TenantId == null && family.RevokedAt == null && family.IdleExpiresAt > now && family.AbsoluteExpiresAt > now)
            .OrderByDescending(family => family.Id == current)
            .ThenByDescending(family => family.LastSeenAt ?? family.CreatedAt).ThenBy(family => family.Id)
            .Select(family => new SessionInfo(family.Id, family.Id == current, family.CreatedAt,
                family.LastSeenAt ?? family.CreatedAt, family.AbsoluteExpiresAt, family.ClientId));
        return SecurityAuthorityUnavailableException.ReadAsync(() => active.ToArrayAsync(cancellationToken));
    }

    internal async Task<bool> RevokeAsync(string subject, long revision, Guid id, CancellationToken cancellationToken)
    {
        var target = database.TokenFamilies.Where(family => family.Id == id && family.Subject == subject && family.TenantId == null);
        var ownership = target.Where(family => family.SecurityRevision == null || family.SecurityRevision <= revision)
            .Select(family => new { family.BrowserLoginId, family.SecurityRevision, family.RevokedAt });
        var owned = await SecurityAuthorityUnavailableException.ReadAsync(() => ownership.SingleOrDefaultAsync(cancellationToken));
        if (owned is null)
            return false;
        if (owned.RevokedAt != null || owned.SecurityRevision != revision)
            return true;

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (owned.BrowserLoginId is { } loginId)
        {
            // Code exchange holds a shared lock on this row through family creation.
            // Serialize explicit revocation with that issuance check for the same login.
            await database.Database.SqlQuery<Guid>($"""
                SELECT Id AS [Value] FROM auth.BrowserLoginSessions WITH (XLOCK, HOLDLOCK)
                WHERE Id = {loginId}
                """).SingleOrDefaultAsync(cancellationToken);
        }

        var now = clock.GetUtcNow();
        await target.Where(family => family.RevokedAt == null && family.SecurityRevision == revision)
            .ExecuteUpdateAsync(setters => setters.SetProperty(family => family.RevokedAt, now), cancellationToken);
        await transaction.CommitAsync(CancellationToken.None);
        return true;
    }

    internal async Task EndBrowserLoginAsync(BrowserLogin login, string subject, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.BrowserLoginSessions.Where(session => session.Id == login.Id && session.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.RevokedAt, now), cancellationToken);
        await database.TokenFamilies.Where(family => family.Subject == subject && family.BrowserLoginId == login.Id &&
                family.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(family => family.RevokedAt, now), cancellationToken);
        await transaction.CommitAsync(CancellationToken.None);
    }
}

internal sealed record SessionInfo(Guid SessionId, bool IsCurrent, DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt, DateTimeOffset AbsoluteExpiresAt, string ClientId);
