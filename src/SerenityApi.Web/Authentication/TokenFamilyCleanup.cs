using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using SerenityApi.Initialization;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.Authentication;

internal sealed class TokenFamilyCleanup(AuthDbContext database, IOpenIddictAuthorizationManager authorizations,
    IOpenIddictTokenManager tokens, TimeProvider clock, ILogger<TokenFamilyCleanup> logger)
{
    internal Task<Guid[]> GetPendingAsync(CancellationToken cancellationToken) =>
        database.TokenFamilies.Where(family => family.RevokedAt != null && family.CleanupCompletedAt == null)
            .OrderBy(family => family.CleanupAttempts).ThenBy(family => family.RevokedAt).ThenBy(family => family.Id)
            .Select(family => family.Id).Take(32).ToArrayAsync(cancellationToken);

    internal async Task RunAsync(Guid id, CancellationToken cancellationToken)
    {
        var pending = database.TokenFamilies.Where(family =>
            family.Id == id && family.RevokedAt != null && family.CleanupCompletedAt == null);
        int? attempt = null;
        try
        {
            var target = await pending.Select(family => new { family.AuthorizationId, family.CleanupAttempts })
                .SingleOrDefaultAsync(cancellationToken);
            if (target is null)
                return;

            var nextAttempt = target.CleanupAttempts + 1;
            var claimed = await pending.Where(family => family.CleanupAttempts == target.CleanupAttempts)
                .ExecuteUpdateAsync(setters => setters.SetProperty(family => family.CleanupAttempts, nextAttempt), cancellationToken);
            if (claimed == 0)
                return;

            attempt = nextAttempt;
            var authorization = await authorizations.FindByIdAsync(target.AuthorizationId, cancellationToken);
            var authorizationClosed = authorization is null ||
                await authorizations.HasStatusAsync(authorization, Statuses.Revoked, cancellationToken) ||
                await authorizations.TryRevokeAsync(authorization, cancellationToken);

            await tokens.RevokeByAuthorizationIdAsync(target.AuthorizationId, cancellationToken);
            if (authorizationClosed)
            {
                var now = clock.GetUtcNow();
                await pending.ExecuteUpdateAsync(setters => setters
                    .SetProperty(family => family.CleanupCompletedAt, now), cancellationToken);
            }
            else
            {
                LogPending(id, attempt, "AuthorizationRevocationNotConfirmed", null);
            }
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            var sqlErrorNumber = FindSqlErrorNumber(exception);
            LogPending(id, attempt, sqlErrorNumber.HasValue ? "SqlServer" : exception.GetType().Name, sqlErrorNumber);
        }
    }

    private void LogPending(Guid id, int? attempt, string failureCategory, int? sqlErrorNumber) =>
        logger.LogWarning("OpenIddict cleanup remains pending for token family {TokenFamilyId} at attempt {Attempt}. " +
            "Failure category {FailureCategory}, SQL error {SqlErrorNumber}.", id, attempt, failureCategory, sqlErrorNumber);

    private static int? FindSqlErrorNumber(Exception exception)
    {
        for (Exception? cause = exception; cause is not null; cause = cause.InnerException)
            if (cause is SqlException sqlException)
                return sqlException.Number;

        return null;
    }
}

internal sealed class TokenFamilyCleanupWorker(IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<TokenFamilyCleanupWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (scope.ServiceProvider.GetService<OperationsHealth>() is { } health)
                    await health.WarnOnStaleCleanupAsync(clock, stoppingToken);
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
            {
                logger.LogWarning("Could not measure revocation cleanup age: {FailureCategory}, SQL error {SqlErrorNumber}.",
                    exception.GetType().Name, (exception as SqlException)?.Number);
            }

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var accountSecurity = scope.ServiceProvider.GetRequiredService<AccountSecurityStore>();
                var accountCleanup = scope.ServiceProvider.GetRequiredService<AccountTokenCleanup>();
                foreach (var work in await accountSecurity.GetPendingAsync(stoppingToken))
                {
                    try
                    {
                        await accountCleanup.RunAsync(work, stoppingToken);
                    }
                    catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
                    {
                        logger.LogWarning("Account token cleanup remains pending for user {UserId} at revision {Revision}.",
                            work.UserId, work.SecurityRevision);
                    }
                }
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
            {
                logger.LogWarning("Could not read the account token cleanup queue.");
            }

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var cleanup = scope.ServiceProvider.GetRequiredService<TokenFamilyCleanup>();
                foreach (var id in await cleanup.GetPendingAsync(stoppingToken))
                {
                    // Isolate tracked protocol entities and failed writes from the next family.
                    await using var itemScope = scopes.CreateAsyncScope();
                    await itemScope.ServiceProvider.GetRequiredService<TokenFamilyCleanup>().RunAsync(id, stoppingToken);
                }
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
            {
                logger.LogWarning("Could not read or update the token family cleanup queue.");
            }
        }
    }
}
