using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.Extensions.Primitives;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using System.Security.Claims;
using System.Text.Encodings.Web;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.Authentication;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class AuthorizationController(
    AccountSignInGate signInGate,
    IOpenIddictApplicationManager applications,
    IAntiforgery antiforgery,
    AuthDbContext database,
    TenantProof tenantProof,
    TenantAuthority tenantAuthority,
    TimeProvider clock) : Controller
{
    private const string CookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    private const string ServerScheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;

    [HttpGet("/connect/authorize")]
    [HttpPost("/connect/authorize")]
    public async Task<IActionResult> Authorize([FromForm] string? decision, CancellationToken cancellationToken)
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The authorization request was not validated by OpenIddict.");
        if (request.HasPromptValue(PromptValues.Login))
        {
            if (!HttpMethods.IsGet(Request.Method))
                return ProtocolError(Errors.LoginRequired);

            var query = new QueryBuilder();
            foreach (var parameter in Request.Query.Where(parameter => parameter.Key != Parameters.Prompt))
                foreach (var value in parameter.Value)
                    query.Add(parameter.Key, value ?? "");
            var returnUrl = Request.PathBase.Add(Request.Path).ToUriComponent() + query.ToQueryString();
            return Challenge(new AuthenticationProperties { RedirectUri = returnUrl }, CookieScheme);
        }

        var cookie = await HttpContext.AuthenticateAsync(CookieScheme);
        var currentUser = await signInGate.ResolveCookieAsync(cookie.Principal, cancellationToken);
        if (currentUser?.FindFirstValue(ClaimTypes.NameIdentifier) is not { } subject ||
            !AccountRevision.TryRead(currentUser, out var revision) ||
            !BrowserLogin.TryRead(cookie.Principal, out var login) ||
            await login.RequiresFreshCredentialsAsync(database, subject, request.ClientId!,
                clock.GetUtcNow(), cancellationToken))
        {
            if (!HttpMethods.IsGet(Request.Method) || request.HasPromptValue(PromptValues.None))
                return ProtocolError(Errors.LoginRequired);

            return Challenge(new AuthenticationProperties { RedirectUri = AuthorizationUrl() }, CookieScheme);
        }

        if (request.HasPromptValue(PromptValues.None))
            return ProtocolError(Errors.ConsentRequired);

        Guid? tenantId = null;
        TenantAuthority.Membership? membership = null;
        var selector = request.GetParameter(TenantProof.TenantIdClaim);
        var consentProof = request.GetParameter(TenantProof.ConsentField);
        var requestedScopes = request.GetScopes();
        if (request.ClientId == TenantProof.ClientId || requestedScopes.Contains(TenantProof.Scope))
        {
            if (!tenantProof.Enabled || request.ClientId != TenantProof.ClientId || !TenantProof.IsTenantScope(requestedScopes) ||
                (StringValues?)selector is not { Count: 1 } selected || !TenantProof.TryParseId(selected[0], out var id) ||
                !AccountRevision.TryReadSubject(subject, out var userId))
                return ProtocolError(Errors.InvalidRequest);

            tenantId = id;
            membership = await tenantAuthority.ReadAsync(id, userId, cancellationToken);
            if (membership is null || (!HttpMethods.IsGet(Request.Method) &&
                ((StringValues?)consentProof is not { Count: 1 } proof ||
                    !tenantProof.VerifyConsent(proof[0], request, subject, login.Id, id, membership.Version))))
                return ProtocolError(Errors.AccessDenied);
        }
        else if (selector is not null || consentProof is not null)
            return ProtocolError(Errors.InvalidRequest);

        if (HttpMethods.IsGet(Request.Method))
        {
            var client = await applications.FindByClientIdAsync(request.ClientId!, cancellationToken);
            if (client is null)
                return ProtocolError(Errors.AccessDenied);

            // The request reached this action after OpenIddict validated the client and redirect URI.
            var redirectUri = request.RedirectUri;
            if (string.IsNullOrEmpty(redirectUri))
            {
                var registered = await applications.GetRedirectUrisAsync(client, cancellationToken);
                if (registered.Length != 1)
                    return ProtocolError(Errors.InvalidRequest);

                redirectUri = registered[0];
            }

            var displayName = await applications.GetDisplayNameAsync(client, cancellationToken) ?? request.ClientId!;
            var consent = tenantId is { } id && membership is not null
                ? new TenantConsent(id, membership.Name,
                    tenantProof.ProtectConsent(request, subject, login.Id, id, membership.Version))
                : null;
            return ConsentPage(displayName, currentUser.Identity!.Name!, request, new Uri(redirectUri), consent);
        }

        if (!string.Equals(decision, "Allow", StringComparison.Ordinal))
            return ProtocolError(Errors.AccessDenied);

        var identity = new ClaimsIdentity(ServerScheme);
        identity.SetClaim(Claims.Subject, subject);
        AccountRevision.Attach(identity, revision);
        if (ManagedClientGuard.AuthorizationSnapshot(HttpContext) is { } registration)
            ManagedClientGuard.Bind(identity, registration);
        login.Attach(identity);
        identity.SetScopes(requestedScopes);
        if (tenantId is { } approvedTenant && membership is not null)
        {
            identity.SetClaim(TenantProof.TenantIdClaim, approvedTenant.ToString("D"));
            identity.FindFirst(TenantProof.TenantIdClaim)!.SetDestinations(Destinations.AccessToken);
            identity.SetClaim(TenantProof.VersionClaim, membership.Version);
            identity.SetResources(TenantProof.Audience);
        }
        else if (requestedScopes.Any(ProofAuthentication.IsApiScope))
            identity.SetResources(ProofAuthentication.WarehouseAudience);

        // OpenIddict persists the ad-hoc authorization and carries its ID into the code.
        // Permissions and the canonical username are resolved for each API request.
        return SignIn(new ClaimsPrincipal(identity), ServerScheme);
    }

    [HttpPost("/connect/token")]
    [EnableCors(ProofAuthentication.TokenCorsPolicy)]
    [IgnoreAntiforgeryToken]
    public async Task<IActionResult> Exchange(CancellationToken cancellationToken)
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The token request was not validated by OpenIddict.");
        if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
            return ProtocolError(Errors.UnsupportedGrantType);
        if (request.GetParameter(TenantProof.TenantIdClaim) is not null ||
            request.GetParameter(TenantProof.ConsentField) is not null || Request.Headers.ContainsKey(TenantProof.TenantHeader))
            return ProtocolError(Errors.InvalidRequest);

        var code = await HttpContext.AuthenticateAsync(ServerScheme);
        if (!code.Succeeded || code.Principal is null ||
            !TenantProof.TryReadTenant(code.Principal, out var tenantId) ||
            (tenantId is not null ? !tenantProof.Enabled || request.ClientId != TenantProof.ClientId :
                request.ClientId == TenantProof.ClientId) ||
            await signInGate.ResolveAsync(code.Principal, cancellationToken) is null)
        {
            return ProtocolError(Errors.InvalidGrant);
        }

        return SignIn(code.Principal, ServerScheme);
    }

    private string AuthorizationUrl() =>
        Request.PathBase.Add(Request.Path).ToUriComponent() + Request.QueryString.ToUriComponent();

    private ContentResult ConsentPage(string client, string username, OpenIddictRequest request, Uri redirectUri,
        TenantConsent? consent)
    {
        var formAction = HtmlEncoder.Default.Encode(Request.PathBase.Add(Request.Path).ToUriComponent());
        var encodedClient = HtmlEncoder.Default.Encode(client);
        var encodedUsername = HtmlEncoder.Default.Encode(username);
        var encodedScopes = HtmlEncoder.Default.Encode(string.Join(", ", request.GetScopes()));
        var accessRequest = string.IsNullOrEmpty(encodedScopes)
            ? "requests authorization."
            : $"requests access to {encodedScopes}.";
        var token = AuthenticationHtml.AntiforgeryInput(antiforgery, HttpContext);
        var protocolFields = AuthorizationFormFields(request);
        var tenantDescription = consent is null ? "" :
            $"<p>Tenant <strong>{HtmlEncoder.Default.Encode(consent.Name)}</strong> ({consent.Id:D}).</p>";
        var tenantFields = consent is null ? "" :
            AuthenticationHtml.HiddenInput(TenantProof.TenantIdClaim, consent.Id.ToString("D")) + "\n" +
            AuthenticationHtml.HiddenInput(TenantProof.ConsentField, consent.Proof);
        return AuthenticationHtml.Page(Response, "Authorize access", $"""
            <p>Signed in as <strong>{encodedUsername}</strong>.</p>
            <p><strong>{encodedClient}</strong> {accessRequest}</p>
            {tenantDescription}
            <form action="{formAction}" method="post">
              {token}
              {protocolFields}
              {tenantFields}
              <button type="submit" name="Decision" value="Allow">Allow</button>
              <button type="submit" name="Decision" value="Deny">Deny</button>
            </form>
            """, consentRedirectUri: redirectUri);
    }

    private static string AuthorizationFormFields(OpenIddictRequest request)
    {
        (string Name, string? Value)[] parameters =
        [
            (Parameters.ClientId, request.ClientId),
            (Parameters.CodeChallenge, request.CodeChallenge),
            (Parameters.CodeChallengeMethod, request.CodeChallengeMethod),
            (Parameters.Nonce, request.Nonce),
            (Parameters.Prompt, request.Prompt),
            (Parameters.RedirectUri, request.RedirectUri),
            (Parameters.ResponseMode, request.ResponseMode),
            (Parameters.ResponseType, request.ResponseType),
            (Parameters.Scope, request.Scope),
            (Parameters.State, request.State)
        ];
        return string.Join('\n', parameters.Where(parameter => parameter.Value is not null)
            .Select(parameter => AuthenticationHtml.HiddenInput(parameter.Name, parameter.Value!)));
    }

    private ForbidResult ProtocolError(string error) => Forbid(new AuthenticationProperties(new Dictionary<string, string?>
    {
        [OpenIddictServerAspNetCoreConstants.Properties.Error] = error
    }), ServerScheme);

    private sealed record TenantConsent(Guid Id, string Name, string Proof);
}
