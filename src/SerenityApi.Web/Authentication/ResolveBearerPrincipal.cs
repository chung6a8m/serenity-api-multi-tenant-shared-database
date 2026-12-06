using OpenIddict.Validation;
using static OpenIddict.Abstractions.OpenIddictConstants;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using System.Security.Claims;

namespace SerenityApi.Authentication;

internal sealed class ResolveBearerPrincipal(IApiPrincipalAdapter adapter, AccountSecurityStore accountSecurity,
    IHttpContextAccessor httpContext, AuthDbContext database, TenantAuthority tenantAuthority, TenantProof tenantProof, TimeProvider clock)
    : IOpenIddictValidationHandler<OpenIddictValidationEvents.ProcessAuthenticationContext>
{
    public async ValueTask HandleAsync(OpenIddictValidationEvents.ProcessAuthenticationContext context)
    {
        if (context.AccessTokenPrincipal is not { } validated)
            return;

        var http = httpContext.HttpContext;
        var cancellationToken = http?.RequestAborted ?? default;
        var clientId = validated.GetClaim(Claims.ClientId);
        var tenantEndpoint = http is not null && TenantProof.IsEndpoint(http);
        if (!TenantProof.TryReadTenant(validated, out var tenantId) || tenantEndpoint != tenantId.HasValue ||
            tenantId.HasValue != (clientId == TenantProof.ClientId) ||
            (tenantId.HasValue && (!tenantProof.Enabled || !validated.HasAudience(TenantProof.Audience))) ||
            (http is not null && !HeaderMatches(http, tenantId)))
        {
            context.Reject(error: Errors.InvalidToken);
            return;
        }

        ManagedClientSnapshot? registration = null;
        if (http?.RequestServices.GetService<IManagedClientRegistry>() is { } registry)
        {
            registration = await SecurityAuthorityUnavailableException.ReadAsync(
                () => registry.GetCurrentAsync(clientId, cancellationToken));
            if (registration is null || !ManagedClientGuard.TryReadGeneration(validated, out var generation) ||
                generation != registration.Generation || !ManagedClientGuard.ScopesAllowed(registration, validated.GetScopes()))
            {
                context.Reject(error: Errors.InvalidToken);
                return;
            }
            ManagedClientGuard.SetCorsSnapshot(http, registration);
        }
        var now = clock.GetUtcNow();
        if (validated.GetExpirationDate() is not { } expiration || expiration <= now ||
            !AccountRevision.TryRead(validated, out var revision) ||
            !AccountRevision.TryReadSubject(validated.GetClaim(Claims.Subject), out var userId) ||
            await accountSecurity.GetActiveRevisionAsync(userId, cancellationToken) != revision)
        {
            context.Reject(error: Errors.InvalidToken);
            return;
        }

        var activeFamily = await TokenFamily.BoundTo(database.TokenFamilies, validated, clientId)
            .Where(family => family.RevokedAt == null && family.AbsoluteExpiresAt > now && family.IdleExpiresAt > now)
            .Select(family => new { family.TenantAuthorityVersion }).SingleOrDefaultAsync(cancellationToken);
        if (activeFamily is null || (tenantId is { } tenant &&
            (activeFamily.TenantAuthorityVersion is null ||
                (await tenantAuthority.ReadAsync(tenant, userId, cancellationToken))?.Version != activeFamily.TenantAuthorityVersion)))
        {
            context.Reject(error: Errors.InvalidToken);
            return;
        }

        var resolved = await adapter.ResolveAsync(validated, cancellationToken);
        if (resolved is null)
        {
            context.Reject(error: Errors.InvalidToken);
            return;
        }

        var identity = (ClaimsIdentity)resolved.Identity!;
        AccountRevision.Attach(identity, revision);
        identity.SetClaim(TokenFamily.IdClaim, validated.GetClaim(TokenFamily.IdClaim));
        identity.SetClaim(Claims.ClientId, clientId);
        if (tenantId is { } currentTenant)
        {
            identity.SetClaim(TenantProof.TenantIdClaim, currentTenant.ToString("D"));
            http!.Features.Set<ITenantContext>(new TenantContext(currentTenant, userId, activeFamily.TenantAuthorityVersion!));
        }
        if (registration is not null)
            ManagedClientGuard.Bind(identity, registration);
        context.AccessTokenPrincipal = resolved;
    }

    private static bool HeaderMatches(HttpContext http, Guid? tenantId) =>
        !http.Request.Headers.TryGetValue(TenantProof.TenantHeader, out var assertion) ||
        (assertion.Count == 1 && TenantProof.TryParseId(assertion[0], out var id) && id == tenantId);
}
