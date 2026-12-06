using OpenIddict.Validation;
using static OpenIddict.Abstractions.OpenIddictConstants;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using System.Security.Claims;

namespace SerenityApi.Authentication;

internal sealed class ResolveBearerPrincipal(IApiPrincipalAdapter adapter, AccountSecurityStore accountSecurity,
    IHttpContextAccessor httpContext, AuthDbContext database, TimeProvider clock)
    : IOpenIddictValidationHandler<OpenIddictValidationEvents.ProcessAuthenticationContext>
{
    public async ValueTask HandleAsync(OpenIddictValidationEvents.ProcessAuthenticationContext context)
    {
        if (context.AccessTokenPrincipal is not { } validated)
            return;

        var http = httpContext.HttpContext;
        var cancellationToken = http?.RequestAborted ?? default;
        var clientId = validated.GetClaim(Claims.ClientId);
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
            await accountSecurity.GetActiveRevisionAsync(userId, cancellationToken) != revision ||
            !await TokenFamily.BoundTo(database.TokenFamilies, validated, clientId)
                .AnyAsync(family => family.RevokedAt == null && family.AbsoluteExpiresAt > now &&
                    family.IdleExpiresAt > now, cancellationToken))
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
        if (registration is not null)
            ManagedClientGuard.Bind(identity, registration);
        context.AccessTokenPrincipal = resolved;
    }
}
