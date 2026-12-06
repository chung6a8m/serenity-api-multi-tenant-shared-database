using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace SerenityApi.Authentication;

internal sealed class TokenFamilyLifecycle(AuthDbContext database, TimeProvider clock, IServiceScopeFactory scopes,
    IHttpContextAccessor http, TenantAuthority tenantAuthority, TenantProof tenantProof, ILogger<TokenFamilyLifecycle> logger) :
    IOpenIddictServerHandler<ValidateTokenContext>,
    IOpenIddictServerHandler<ProcessSignInContext>,
    IOpenIddictServerHandler<ProcessErrorContext>
{
    private ClaimsPrincipal? refreshCandidate;
    private string? refreshClient;
    private DateTimeOffset? absoluteDeadline;
    private DateTimeOffset idleDeadline;
    private bool managedCodeIssuance;

    private ManagedClientRegistry? Registry =>
        http.HttpContext?.RequestServices.GetService<ManagedClientRegistry>();

    public async ValueTask HandleAsync(ValidateTokenContext context)
    {
        if (context is not { EndpointType: OpenIddictServerEndpointType.Token, Principal: { } principal, Request: { } request })
            return;

        var clientId = request.ClientId;
        if (!TenantProof.TryReadTenant(principal, out var tenantId) ||
            tenantId.HasValue != (clientId == TenantProof.ClientId) || (tenantId.HasValue && !tenantProof.Enabled))
        {
            context.Reject(Errors.InvalidToken);
            return;
        }
        if (Registry is { } registry &&
            (await registry.GetCurrentAsync(clientId, context.CancellationToken) is not { } current ||
                !MatchesRegistration(principal, current) || !principal.HasPresenter(current.ClientId)))
        {
            context.Reject(Errors.InvalidToken);
            return;
        }

        if (!request.IsRefreshTokenGrantType() || !principal.HasTokenType(TokenTypeIdentifiers.RefreshToken))
            return;
        if (string.IsNullOrEmpty(clientId) || !principal.HasPresenter(clientId) ||
            !TokenFamily.TryGetGeneration(principal, out var generation))
        {
            context.Reject(Errors.InvalidToken);
            return;
        }

        var family = await TokenFamily.BoundTo(database.TokenFamilies.AsNoTracking(), principal, clientId)
            .SingleOrDefaultAsync(context.CancellationToken);
        if (family is { RevokedAt: null } && family.RefreshGeneration > generation)
        {
            await BlockReplayAsync(principal, clientId);
            context.Reject(Errors.InvalidToken);
            return;
        }

        var now = clock.GetUtcNow();
        if (family is null || family.RevokedAt is not null || family.RefreshGeneration != generation ||
            family.AbsoluteExpiresAt <= now || family.IdleExpiresAt <= now ||
            principal.GetExpirationDate() is not { } expiration || expiration <= now)
        {
            context.Reject(Errors.InvalidToken);
            return;
        }

        // If the protocol rejects the same token after another request commits, the error hook
        // checks this bound, cryptographically verified candidate against the committed generation.
        refreshCandidate = principal;
        refreshClient = clientId;
    }

    public async ValueTask HandleAsync(ProcessSignInContext context)
    {
        if (context.Principal is not { } principal)
            return;

        var registry = Registry;
        var authorize = context.EndpointType == OpenIddictServerEndpointType.Authorization;
        if (context.EndpointType != OpenIddictServerEndpointType.Token && (!authorize || registry is null))
            return;

        var now = DateTimeOffset.FromUnixTimeSeconds(clock.GetUtcNow().ToUnixTimeSeconds());
        await database.Database.BeginTransactionAsync(context.CancellationToken);
        long? registrationGeneration = null;
        if (registry is not null)
        {
            var current = await registry.LockCurrentAsync(context.Request.ClientId, context.CancellationToken);
            if (current is null || !MatchesRegistration(principal, current))
            {
                context.Reject(authorize ? Errors.AccessDenied : Errors.InvalidGrant);
                return;
            }
            registrationGeneration = current.Generation;
        }

        if (authorize)
        {
            managedCodeIssuance = true;
            return;
        }

        if (!TenantProof.TryReadTenant(principal, out var tenantId))
        {
            context.Reject(Errors.InvalidGrant);
            return;
        }

        if (context.Request.IsAuthorizationCodeGrantType())
        {
            var subject = principal.GetClaim(Claims.Subject) ?? throw new InvalidOperationException("Missing subject.");
            var clientId = context.ClientId ?? throw new InvalidOperationException("Missing client.");
            if (!AccountRevision.TryReadSubject(subject, out var userId) ||
                !AccountRevision.TryRead(principal, out var revision) ||
                !BrowserLogin.TryRead(principal, out var login) ||
                await LockBrowserLoginDeadlineAsync(userId, revision, login.Id, context.CancellationToken) is not { } storedDeadline)
            {
                context.Reject(Errors.InvalidGrant);
                return;
            }

            if (storedDeadline < login.AbsoluteExpiresAt)
                login = login with { AbsoluteExpiresAt = storedDeadline };
            if (await login.RequiresFreshCredentialsAsync(database, subject, clientId, clock.GetUtcNow(),
                context.CancellationToken))
            {
                context.Reject(Errors.InvalidGrant);
                return;
            }

            var tenantVersion = principal.GetClaim(TenantProof.VersionClaim);
            if (tenantId is { } tenant &&
                !await HasCurrentTenantAuthority(tenant, subject, tenantVersion, context.CancellationToken))
            {
                context.Reject(Errors.InvalidGrant);
                return;
            }

            var idleExpiresAt = now + TokenFamily.IdleLifetime;
            var family = new TokenFamily
            {
                Id = Guid.NewGuid(),
                BrowserLoginId = login.Id,
                Subject = subject,
                SecurityRevision = revision,
                TenantId = tenantId,
                TenantAuthorityVersion = tenantVersion,
                ClientId = clientId,
                ClientGeneration = registrationGeneration,
                AuthorizationId = principal.GetAuthorizationId() ?? throw new InvalidOperationException("Missing authorization."),
                CreatedAt = now,
                LastSeenAt = now,
                AbsoluteExpiresAt = login.AbsoluteExpiresAt,
                IdleExpiresAt = idleExpiresAt < login.AbsoluteExpiresAt ? idleExpiresAt : login.AbsoluteExpiresAt
            };
            database.TokenFamilies.Add(family);
            await database.SaveChangesAsync(context.CancellationToken);
            absoluteDeadline = family.AbsoluteExpiresAt;
            idleDeadline = family.IdleExpiresAt;
            BrowserLogin.Clear(principal);
            principal.SetClaim(TenantProof.VersionClaim, (string?)null);
            principal.SetClaim(TokenFamily.IdClaim, family.Id.ToString("D"));
            principal.FindFirst(TokenFamily.IdClaim)!.SetDestinations(Destinations.AccessToken);
            principal.FindFirst(ManagedClientGuard.GenerationClaim)?.SetDestinations(Destinations.AccessToken);
            principal.SetClaim(TokenFamily.GenerationClaim, "0");
            return;
        }

        if (!context.Request.IsRefreshTokenGrantType() ||
            !TokenFamily.TryGetGeneration(principal, out var generation))
        {
            context.Reject(Errors.InvalidGrant);
            return;
        }

        var bound = TokenFamily.BoundTo(database.TokenFamilies, principal, context.ClientId);
        if (tenantId is { } refreshTenant)
        {
            var tenantVersion = await bound.Select(family => family.TenantAuthorityVersion)
                .SingleOrDefaultAsync(context.CancellationToken);
            if (!await HasCurrentTenantAuthority(refreshTenant, principal.GetClaim(Claims.Subject), tenantVersion,
                    context.CancellationToken))
            {
                context.Reject(Errors.InvalidGrant);
                return;
            }
        }

        var updated = await bound.Where(family => family.RevokedAt == null && family.RefreshGeneration == generation &&
                family.IdleExpiresAt > now && family.AbsoluteExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(family => family.RefreshGeneration, family => family.RefreshGeneration + 1)
                .SetProperty(family => family.LastSeenAt, now)
                .SetProperty(family => family.IdleExpiresAt, family =>
                    family.AbsoluteExpiresAt < now + TokenFamily.IdleLifetime
                        ? family.AbsoluteExpiresAt : now + TokenFamily.IdleLifetime), context.CancellationToken);

        if (updated == 0)
        {
            await RollBackAsync();
            await BlockReplayAsync(principal, context.ClientId);
            context.Reject(Errors.InvalidGrant);
            return;
        }

        var deadlines = await bound.Select(family => new { family.AbsoluteExpiresAt, family.IdleExpiresAt })
            .SingleAsync(context.CancellationToken);
        // Check time again after acquiring the row lock. A wait must never extend an expired family.
        if (principal.GetExpirationDate() is not { } expiry || expiry <= clock.GetUtcNow() ||
            deadlines.AbsoluteExpiresAt <= clock.GetUtcNow())
        {
            context.Reject(Errors.InvalidGrant);
            return;
        }

        absoluteDeadline = deadlines.AbsoluteExpiresAt;
        idleDeadline = deadlines.IdleExpiresAt;
        principal.SetClaim(TokenFamily.GenerationClaim, (generation + 1).ToString(CultureInfo.InvariantCulture));
    }

    private async Task<bool> HasCurrentTenantAuthority(Guid tenantId, string? subject, string? expectedVersion,
        CancellationToken cancellationToken) =>
        expectedVersion is not null && AccountRevision.TryReadSubject(subject, out var userId) &&
        (await tenantAuthority.ReadAsync(tenantId, userId, cancellationToken))?.Version == expectedVersion;

    private static bool MatchesRegistration(ClaimsPrincipal principal, ManagedClientSnapshot current) =>
        ManagedClientGuard.TryReadGeneration(principal, out var generation) && generation == current.Generation &&
        ManagedClientGuard.ScopesAllowed(current, principal.GetScopes());

    private async Task<DateTimeOffset?> LockBrowserLoginDeadlineAsync(int userId, long revision, Guid loginId,
        CancellationToken cancellationToken)
    {
        // Use the existing issuance transaction on Default. Hold shared locks in account,
        // browser, family order so a successful mutation cannot miss a late family binding.
        if (!await database.Database.SqlQuery<int>($"""
            SELECT UserId AS [Value] FROM dbo.Users WITH (HOLDLOCK)
            WHERE UserId = {userId} AND SecurityRevision = {revision} AND IsActive = 1
            """).AnyAsync(cancellationToken))
            return null;

        return await database.BrowserLoginSessions.FromSqlInterpolated($"""
            SELECT Id, AbsoluteExpiresAt, RevokedAt FROM auth.BrowserLoginSessions WITH (HOLDLOCK)
            WHERE Id = {loginId}
            """).Where(session => session.RevokedAt == null)
            .Select(session => (DateTimeOffset?)session.AbsoluteExpiresAt).SingleOrDefaultAsync(cancellationToken);
    }

    internal void CapTokenExpirations(ProcessSignInContext context)
    {
        if (absoluteDeadline is not { } absolute)
            return;

        if (context.AccessTokenPrincipal is { } access && access.GetCreationDate() is { } created)
        {
            var accessDeadline = created + TokenFamily.AccessLifetime;
            access.SetExpirationDate(accessDeadline < absolute ? accessDeadline : absolute);
        }

        context.RefreshTokenPrincipal?.SetExpirationDate(idleDeadline);
    }

    internal async ValueTask CommitAsync(ProcessSignInContext context)
    {
        if (managedCodeIssuance && database.Database.CurrentTransaction is { } authorization)
        {
            await authorization.CommitAsync(CancellationToken.None);
            await authorization.DisposeAsync();
            return;
        }

        if (absoluteDeadline is { } absolute && database.Database.CurrentTransaction is { } transaction)
        {
            if (absolute <= clock.GetUtcNow())
            {
                context.Reject(Errors.InvalidGrant);
                return;
            }

            // Once both official token writes and the family update have completed, the commit has
            // its own outcome even if the client disconnects before receiving the response.
            await transaction.CommitAsync(CancellationToken.None);
            logger.LogInformation("{Transition} committed for token family {TokenFamilyId} in request {TraceId}.",
                context.Request.IsRefreshTokenGrantType() ? "RefreshRotated" : "TokenFamilyCreated",
                context.Principal?.GetClaim(TokenFamily.IdClaim), http.HttpContext?.TraceIdentifier);
            await transaction.DisposeAsync();
        }
    }

    public async ValueTask HandleAsync(ProcessErrorContext context)
    {
        await RollBackAsync();
        if (refreshCandidate is { } candidate)
            await BlockReplayAsync(candidate, refreshClient);
    }

    private async Task RollBackAsync()
    {
        if (database.Database.CurrentTransaction is { } transaction)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            await transaction.DisposeAsync();
        }
    }

    private async Task BlockReplayAsync(ClaimsPrincipal principal, string? clientId)
    {
        if (!TokenFamily.TryGetGeneration(principal, out var generation))
            return;

        var bound = TokenFamily.BoundTo(database.TokenFamilies, principal, clientId);
        var now = clock.GetUtcNow();
        var revoked = await bound.Where(family => family.RevokedAt == null && family.RefreshGeneration > generation)
            .ExecuteUpdateAsync(setters => setters.SetProperty(family => family.RevokedAt, now));
        if (revoked != 0 && Guid.TryParseExact(principal.GetClaim(TokenFamily.IdClaim), "D", out var id))
        {
            logger.LogInformation("RefreshReuseRevoked committed for token family {TokenFamilyId} in request {TraceId}.",
                id, http.HttpContext?.TraceIdentifier);
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TokenFamilyCleanup>().RunAsync(id, CancellationToken.None);
        }
    }
}

internal sealed class CapFamilyTokenExpirations(TokenFamilyLifecycle lifecycle)
    : IOpenIddictServerHandler<ProcessSignInContext>
{
    public ValueTask HandleAsync(ProcessSignInContext context)
    {
        lifecycle.CapTokenExpirations(context);
        return ValueTask.CompletedTask;
    }
}

internal sealed class CommitFamilyIssuance(TokenFamilyLifecycle lifecycle)
    : IOpenIddictServerHandler<ProcessSignInContext>
{
    public ValueTask HandleAsync(ProcessSignInContext context) => lifecycle.CommitAsync(context);
}
