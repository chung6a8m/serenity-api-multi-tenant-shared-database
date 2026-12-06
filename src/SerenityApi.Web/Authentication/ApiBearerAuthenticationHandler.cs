using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using OpenIddict.Validation.AspNetCore;
using System.Text.Encodings.Web;

namespace SerenityApi.Authentication;

internal sealed class ApiBearerAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    internal const string SchemeName = "ProofApiBearer";
    internal const string BearerScheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;

    protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
        SecurityAuthorityUnavailableException.ReadAsync(() => Context.AuthenticateAsync(BearerScheme));
}
