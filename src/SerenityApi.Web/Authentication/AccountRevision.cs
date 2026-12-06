using OpenIddict.Abstractions;
using System.Globalization;
using System.Security.Claims;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.Authentication;

internal static class AccountRevision
{
    internal const string Claim = "sapi_security_revision";

    internal static bool TryRead(ClaimsPrincipal principal, out long revision) =>
        long.TryParse(principal.GetClaim(Claim), NumberStyles.None, CultureInfo.InvariantCulture, out revision);

    internal static bool TryReadSubject(string? value, out int userId) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out userId) &&
        userId > 0 && value == userId.ToString(CultureInfo.InvariantCulture);

    internal static void Attach(ClaimsIdentity identity, long revision)
    {
        identity.SetClaim(Claim, revision.ToString(CultureInfo.InvariantCulture));
        identity.FindFirst(Claim)!.SetDestinations(Destinations.AccessToken);
    }
}
