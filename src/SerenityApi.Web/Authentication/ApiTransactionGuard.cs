using OpenIddict.Abstractions;
using System.Security.Claims;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.Authentication;

internal static class ApiTransactionGuard
{
    internal static async Task EnsureAsync(IUnitOfWork unitOfWork, ClaimsPrincipal user, TimeProvider clock,
        CancellationToken cancellationToken, TenantContext? tenant = null, bool lockTenantForAdministration = false)
    {
        var subject = user.GetClaim(Claims.Subject);
        if (user.Identity?.IsAuthenticated != true ||
            !AccountRevision.TryReadSubject(subject, out var userId) ||
            user.FindFirstValue(ClaimTypes.NameIdentifier) != subject ||
            !AccountRevision.TryRead(user, out var revision) ||
            !Guid.TryParseExact(user.GetClaim(TokenFamily.IdClaim), "D", out var familyId) ||
            user.GetExpirationDate() is not { } accessExpiresAt)
        {
            throw InvalidToken();
        }

        if (tenant is not null && tenant.UserId != userId)
            throw InvalidToken();

        // Read registry, account and family on the same Serenity transaction.
        // HOLDLOCK keeps shared locks through the Warehouse operation.
        var familyExpiresAt = await SecurityAuthorityUnavailableException.ReadAsync(async () =>
        {
            var connection = unitOfWork.Connection;
            await connection.EnsureOpenAsync(cancellationToken);
            if (!unitOfWork.HasStartedTransaction || connection.GetCurrentActualTransaction() is null)
                throw new InvalidOperationException("Warehouse access requires an active SQL transaction.");

            long? clientGeneration = ManagedClientGuard.TryReadGeneration(user, out var generation) ? generation : null;
            if (clientGeneration is not null)
            {
                var clientId = user.GetClaim(Claims.ClientId);
                var current = (await SqlMapper.QueryAsync<long?>(connection, """
                    SELECT Generation FROM auth.ManagedClients WITH (HOLDLOCK)
                    WHERE ClientId = @clientId AND Enabled = 1 AND ApplicationId IS NOT NULL
                    """, new { clientId }, cancellationToken: cancellationToken)).SingleOrDefault();
                if (current != clientGeneration)
                    return null;
            }

            var activeRevision = (await SqlMapper.QueryAsync<long?>(connection, """
                SELECT SecurityRevision FROM dbo.Users WITH (HOLDLOCK)
                WHERE UserId = @userId AND IsActive = 1
                """, new { userId }, cancellationToken: cancellationToken)).SingleOrDefault();
            if (activeRevision != revision)
                return null;

            var tenantId = tenant?.TenantId;
            var authorityVersion = tenant?.AuthorityVersion;
            var expiresAt = (await SqlMapper.QueryAsync<DateTimeOffset?>(connection, """
                SELECT CASE WHEN IdleExpiresAt < AbsoluteExpiresAt THEN IdleExpiresAt ELSE AbsoluteExpiresAt END
                FROM auth.TokenFamilies WITH (HOLDLOCK)
                WHERE Id = @familyId AND Subject = @subject AND SecurityRevision = @revision AND RevokedAt IS NULL
                  AND (ClientGeneration = @clientGeneration OR (ClientGeneration IS NULL AND @clientGeneration IS NULL))
                  AND ((TenantId IS NULL AND @tenantId IS NULL) OR
                       (TenantId = @tenantId AND TenantAuthorityVersion = @authorityVersion))
                """, new { familyId, subject, revision, clientGeneration, tenantId, authorityVersion },
                cancellationToken: cancellationToken)).SingleOrDefault();
            if (expiresAt is null || tenant is null)
                return expiresAt;

            if (lockTenantForAdministration)
            {
                // Acquire the revision writer's lock before any tenant authority read in this transaction.
                await SqlMapper.QueryAsync<int>(connection, """
                    SELECT 1 FROM dbo.Tenants WITH (XLOCK, HOLDLOCK) WHERE TenantId = @tenantId;
                    """, new { tenantId = tenant.TenantId }, cancellationToken: cancellationToken);
            }
            var membership = await TenantAuthority.ReadAsync(connection, tenant.TenantId, userId, cancellationToken);
            return membership?.Version == authorityVersion ? expiresAt : null;
        });

        var now = clock.GetUtcNow();
        if (accessExpiresAt <= now || familyExpiresAt is null || familyExpiresAt <= now)
            throw InvalidToken();
    }

    private static ValidationError InvalidToken() =>
        new("NotLoggedIn", null, "A valid bearer token is required.");
}
