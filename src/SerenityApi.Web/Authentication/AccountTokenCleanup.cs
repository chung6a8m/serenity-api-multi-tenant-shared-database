using Microsoft.EntityFrameworkCore;
using Serenity.Extensions;
using System.Globalization;

namespace SerenityApi.Authentication;

internal sealed class AccountTokenRevoker(AccountSecurityStore accountSecurity) : IAccountTokenRevoker
{
    public void RevokeAll(string userId)
    {
        if (AccountRevision.TryReadSubject(userId, out var id))
            accountSecurity.RevokeAll(id);
    }
}

internal sealed class AccountTokenCleanup(AccountSecurityStore accountSecurity, AuthDbContext database,
    TimeProvider clock)
{
    internal async Task RunAsync(AccountTokenRevocation work, CancellationToken cancellationToken)
    {
        if (!await accountSecurity.StartAttemptAsync(work, cancellationToken))
            return;

        var subject = work.UserId.ToString(CultureInfo.InvariantCulture);
        var now = clock.GetUtcNow();
        await database.TokenFamilies.Where(family => family.Subject == subject && family.RevokedAt == null &&
                (family.SecurityRevision == null || family.SecurityRevision < work.SecurityRevision))
            .ExecuteUpdateAsync(setters => setters.SetProperty(family => family.RevokedAt, now), cancellationToken);

        // The family rows are now the durable queue for OpenIddict writes. If the
        // process stops before this acknowledgment, repeating the handoff is safe.
        await accountSecurity.CompleteAsync(work, cancellationToken);
    }
}
