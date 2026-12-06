using System.Text.Json;

namespace SerenityApi.Sdk;

public enum ClientCallbackKind
{
    Web,
    Native,
    DevelopmentLoopback
}

public sealed class ClientProfile
{
    public ClientProfile(Uri authority, string clientId, IEnumerable<string> scopes, Uri redirectUri,
        ClientCallbackKind callbackKind = ClientCallbackKind.Web)
    {
        ArgumentNullException.ThrowIfNull(authority);
        ArgumentNullException.ThrowIfNull(redirectUri);
        ArgumentNullException.ThrowIfNull(scopes);
        if (!authority.IsAbsoluteUri || authority.Scheme != Uri.UriSchemeHttps || authority.AbsolutePath != "/" ||
            string.IsNullOrEmpty(authority.Host) || HasForbiddenUriPart(authority) || authority.Query.Length != 0)
            throw new ArgumentException("The authority must be an HTTPS origin.", nameof(authority));
        if (clientId is not { Length: > 0 and <= 100 } ||
            clientId.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '.' or '_' or '~')))
            throw new ArgumentException("Invalid public client identifier.", nameof(clientId));
        if (!redirectUri.IsAbsoluteUri || HasForbiddenUriPart(redirectUri) || !IsValidRedirect(redirectUri, callbackKind))
            throw new ArgumentException("Invalid client redirect URI.", nameof(redirectUri));

        var requestedScopes = scopes.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (requestedScopes.Length == 0 || requestedScopes.Any(scope => string.IsNullOrEmpty(scope) ||
            scope.Any(character => character is < '!' or > '~' or '"' or '\\')))
            throw new ArgumentException("Invalid OAuth scope list.", nameof(scopes));

        Authority = new Uri(authority.GetLeftPart(UriPartial.Authority));
        ClientId = clientId;
        Scopes = Array.AsReadOnly(requestedScopes);
        RedirectUri = redirectUri;
        CallbackKind = callbackKind;
    }

    public Uri Authority { get; }
    public string ClientId { get; }
    public IReadOnlyList<string> Scopes { get; }
    public Uri RedirectUri { get; }
    public ClientCallbackKind CallbackKind { get; }

    public string SessionPartition(string subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        return JsonSerializer.Serialize(new[] { Authority.GetLeftPart(UriPartial.Authority), ClientId, subject });
    }

    private static bool IsValidRedirect(Uri redirect, ClientCallbackKind kind) => kind switch
    {
        ClientCallbackKind.Web => redirect.Scheme == Uri.UriSchemeHttps && redirect.Host.Length != 0,
        ClientCallbackKind.Native => IsLiteralLoopback(redirect) && redirect.IsDefaultPort &&
            redirect.OriginalString.StartsWith("http://" + redirect.Host + "/", StringComparison.Ordinal),
        ClientCallbackKind.DevelopmentLoopback => IsLiteralLoopback(redirect) && !redirect.IsDefaultPort,
        _ => false
    };

    private static bool IsLiteralLoopback(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttp && uri.Host is ("127.0.0.1" or "[::1]") && uri.Query.Length == 0;

    private static bool HasForbiddenUriPart(Uri uri) =>
        uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 ||
        uri.OriginalString.IndexOfAny(['*', '#', '\\', '@']) >= 0;
}
