using System.Security.Claims;

namespace SerenityApi.Authentication;

public interface IApiPrincipalAdapter
{
    ValueTask<ClaimsPrincipal?> ResolveAsync(ClaimsPrincipal validatedPrincipal, CancellationToken cancellationToken);
}
