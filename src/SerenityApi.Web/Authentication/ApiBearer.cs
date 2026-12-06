using Microsoft.AspNetCore.Authentication;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.Authentication;

internal static class ApiBearer
{
    public static ChallengeResult InvalidTokenChallenge()
    {
        var properties = new AuthenticationProperties();
        properties.Items[OpenIddictValidationAspNetCoreConstants.Properties.Error] = Errors.InvalidToken;
        return new ChallengeResult(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme, properties);
    }
}
