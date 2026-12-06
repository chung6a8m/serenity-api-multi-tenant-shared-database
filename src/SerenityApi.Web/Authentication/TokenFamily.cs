using System.Globalization;
using System.Security.Claims;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.Authentication;

internal sealed class TokenFamily
{
    internal const string IdClaim = "sapi_family";
    internal const string GenerationClaim = "sapi_refresh_generation";
    internal static readonly TimeSpan AccessLifetime = TimeSpan.FromMinutes(5);
    internal static readonly TimeSpan IdleLifetime = TimeSpan.FromDays(7);
    internal static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromDays(30);

    public Guid Id { get; init; }
    public Guid? BrowserLoginId { get; init; }
    public required string Subject { get; init; }
    public long? ClientGeneration { get; init; }
    public required string ClientId { get; init; }
    public required string AuthorizationId { get; init; }
    public long? SecurityRevision { get; init; }
    public Guid? TenantId { get; init; }
    public string? TenantAuthorityVersion { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? LastSeenAt { get; init; }
    public DateTimeOffset AbsoluteExpiresAt { get; init; }
    public DateTimeOffset IdleExpiresAt { get; init; }
    public long RefreshGeneration { get; init; }
    public DateTimeOffset? RevokedAt { get; init; }
    public int CleanupAttempts { get; init; }
    public DateTimeOffset? CleanupCompletedAt { get; init; }

    internal static IQueryable<TokenFamily> BoundTo(IQueryable<TokenFamily> families,
        ClaimsPrincipal principal, string? clientId)
    {
        if (!Guid.TryParseExact(principal.GetClaim(IdClaim), "D", out var id) ||
            principal.GetClaim(Claims.Subject) is not { } subject ||
            principal.GetAuthorizationId() is not { } authorizationId || clientId is null ||
            !AccountRevision.TryRead(principal, out var revision) ||
            !TenantProof.TryReadTenant(principal, out var tenantId))
            return families.Where(_ => false);

        long? registrationGeneration = ManagedClientGuard.TryReadGeneration(principal, out var current) ? current : null;
        return families.Where(family => family.Id == id && family.Subject == subject &&
            family.ClientGeneration == registrationGeneration && family.ClientId == clientId &&
            family.AuthorizationId == authorizationId && family.SecurityRevision == revision && family.TenantId == tenantId);
    }

    internal static bool TryGetGeneration(ClaimsPrincipal principal, out long generation) =>
        long.TryParse(principal.GetClaim(GenerationClaim), NumberStyles.None, CultureInfo.InvariantCulture,
            out generation);
}
