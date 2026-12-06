using OpenIddict.Abstractions;
using SerenityApi.Administration;
using System.Globalization;
using System.Security.Claims;

namespace SerenityApi.Authentication;

internal sealed class ApiPrincipalAdapter(ISqlConnections connections) : IApiPrincipalAdapter
{
    public async ValueTask<ClaimsPrincipal?> ResolveAsync(ClaimsPrincipal validatedPrincipal, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var subject = validatedPrincipal.GetClaim(OpenIddictConstants.Claims.Subject);
        if (validatedPrincipal.Identity?.IsAuthenticated != true ||
            !int.TryParse(subject, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ||
            id <= 0 || subject != id.ToString(CultureInfo.InvariantCulture))
            return null;

        using var connection = connections.NewFor<UserRow>();
        var user = await connection.TryByIdAsync<UserRow>(id, query => query.Select(
            UserRow.Fields.UserId, UserRow.Fields.Username, UserRow.Fields.IsActive), cancellationToken);
        if (user is not { IsActive: 1 } || string.IsNullOrEmpty(user.Username))
            return null;

        var identity = new ClaimsIdentity(validatedPrincipal.Identity.AuthenticationType);
        identity.AddClaim(new Claim(OpenIddictConstants.Claims.Subject, subject));
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, subject));
        identity.AddClaim(new Claim(ClaimTypes.Name, user.Username));
        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(validatedPrincipal.GetScopes());
        principal.SetCreationDate(validatedPrincipal.GetCreationDate());
        principal.SetExpirationDate(validatedPrincipal.GetExpirationDate());
        return principal;
    }
}
