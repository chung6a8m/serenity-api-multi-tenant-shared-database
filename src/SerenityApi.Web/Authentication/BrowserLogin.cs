using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace SerenityApi.Authentication;

internal readonly record struct BrowserLogin(Guid Id, DateTimeOffset AbsoluteExpiresAt)
{
    private const string IdClaim = "sapi_browser_login";
    private const string DeadlineClaim = "sapi_browser_login_deadline";

    internal static BrowserLogin Start(DateTimeOffset now) =>
        new(Guid.NewGuid(), DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds()) + TokenFamily.AbsoluteLifetime);

    internal static bool TryRead(ClaimsPrincipal? principal, out BrowserLogin login)
    {
        login = default;
        if (!Guid.TryParseExact(principal?.FindFirstValue(IdClaim), "D", out var id) ||
            !DateTimeOffset.TryParseExact(principal?.FindFirstValue(DeadlineClaim), "O",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var deadline))
            return false;

        login = new BrowserLogin(id, deadline);
        return true;
    }

    internal void Attach(ClaimsIdentity identity)
    {
        identity.SetClaim(IdClaim, Id.ToString("D"));
        identity.SetClaim(DeadlineClaim, AbsoluteExpiresAt.ToString("O", CultureInfo.InvariantCulture));
    }

    internal static void Clear(ClaimsPrincipal principal)
    {
        principal.SetClaim(IdClaim, (string?)null);
        principal.SetClaim(DeadlineClaim, (string?)null);
    }

    internal Task<bool> RequiresFreshCredentialsAsync(AuthDbContext database, string subject,
        string clientId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (AbsoluteExpiresAt <= now)
            return Task.FromResult(true);

        var loginId = Id;
        return database.TokenFamilies.AnyAsync(family => family.BrowserLoginId == loginId &&
            family.Subject == subject && family.ClientId == clientId &&
            (family.RevokedAt != null || family.IdleExpiresAt <= now || family.AbsoluteExpiresAt <= now), cancellationToken);
    }
}
