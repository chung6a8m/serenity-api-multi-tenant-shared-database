using OpenIddict.Abstractions;
using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text.Json;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.Authentication;

internal sealed record ManagedClientRegistration(string ClientId, string DisplayName, bool Native,
    string[] RedirectUris, string[] AllowedScopes, bool AllowRefresh, string[] BrowserOrigins, bool Enabled)
{
    internal string Fingerprint => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
        new { Native, RedirectUris, AllowedScopes, AllowRefresh, BrowserOrigins })));

    internal static FrozenDictionary<string, ManagedClientRegistration> ReadManifest(IConfiguration config)
    {
        var legacy = config.GetSection("Authentication:Client");
        var plural = config.GetSection("Authentication:Clients");
        if (legacy.GetChildren().Any() && plural.GetChildren().Any())
            throw new InvalidOperationException("Configure Authentication:Client or Authentication:Clients, not both.");

        var registrations = new Dictionary<string, ManagedClientRegistration>(StringComparer.OrdinalIgnoreCase);
        if (legacy.GetChildren().Any())
        {
            ValidateFields(legacy, ["Id", "RedirectUri", "EnableBrowserCors"]);
            var uri = ReadUri(legacy["RedirectUri"], native: false, origin: false);
            var origins = ReadFlag(legacy, "EnableBrowserCors", false) ? new[] { uri.GetLeftPart(UriPartial.Authority) } : [];
            Add(new(ReadId(legacy["Id"]), legacy["Id"]!, false, [uri.OriginalString],
                [ProofAuthentication.WarehouseScope, ProofAuthentication.WarehouseWriteScope], true, origins, true));
        }

        foreach (var section in plural.GetChildren())
        {
            ValidateFields(section, ["ClientId", "DisplayName", "Kind", "RedirectUris",
                "AllowedScopes", "AllowRefresh", "BrowserOrigins", "Enabled"]);
            var id = ReadId(section["ClientId"]);
            var displayName = section["DisplayName"] ?? id;
            if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > 200)
                throw InvalidManifest();
            var native = section["Kind"] switch
            {
                "Native" => true,
                "Web" => false,
                _ => throw InvalidManifest()
            };
            var redirects = ReadList(section, "RedirectUris", value => ReadUri(value, native, false).OriginalString);
            var origins = ReadList(section, "BrowserOrigins", value => ReadUri(value, false, true).GetLeftPart(UriPartial.Authority));
            var scopes = ReadList(section, "AllowedScopes",
                value => ProofAuthentication.IsApiScope(value) ? value : throw InvalidManifest());
            if (redirects.Length == 0 || (native && origins.Length != 0))
                throw InvalidManifest();
            Add(new(id, displayName, native, redirects, scopes, ReadFlag(section, "AllowRefresh", false),
                origins, ReadFlag(section, "Enabled", true)));
        }

        return registrations.Values.ToFrozenDictionary(item => item.ClientId, StringComparer.Ordinal);

        void Add(ManagedClientRegistration registration)
        {
            if (!registrations.TryAdd(registration.ClientId, registration))
                throw InvalidManifest();
        }
    }

    private static string ReadId(string? id)
    {
        if (id is not { Length: > 0 and <= 100 } ||
            id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '.' or '_' or '~')) ||
            id.Equals(ProofAuthentication.ClientId, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(ProofAuthentication.WebProbeClientId, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(ProofAuthentication.DotNetProbeClientId, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(TenantProof.ClientId, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(TenantProof.WebClientId, StringComparison.OrdinalIgnoreCase) ||
            id.Equals(TenantProof.NativeClientId, StringComparison.OrdinalIgnoreCase))
            throw InvalidManifest();
        return id;
    }

    private static bool ReadFlag(IConfiguration section, string key, bool fallback) =>
        section[key] is not { } raw ? fallback : bool.TryParse(raw, out var value) ? value : throw InvalidManifest();

    private static void ValidateFields(IConfiguration section, string[] fields)
    {
        if (section.GetChildren().Any(child => !fields.Contains(child.Key, StringComparer.OrdinalIgnoreCase)))
            throw InvalidManifest();
    }

    private static string[] ReadList(IConfiguration section, string key, Func<string, string> validate)
    {
        var list = section.GetSection(key);
        if (!string.IsNullOrEmpty(list.Value))
            throw InvalidManifest();
        var values = list.GetChildren().Select(child => child.Value is { } value && !child.GetChildren().Any()
            ? validate(value) : throw InvalidManifest()).ToArray();
        if (values.Distinct(StringComparer.Ordinal).Count() != values.Length)
            throw InvalidManifest();
        return values.Order(StringComparer.Ordinal).ToArray();
    }

    private static Uri ReadUri(string? value, bool native, bool origin)
    {
        if (value is null || value.Any(char.IsWhiteSpace) || value.IndexOfAny(['*', '#', '\\']) >= 0 ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo) || uri.GetLeftPart(UriPartial.Authority).Contains('@') ||
            uri.Scheme != (native ? Uri.UriSchemeHttp : Uri.UriSchemeHttps))
            throw InvalidManifest();

        var authority = uri.GetLeftPart(UriPartial.Authority);
        if (native && (authority is not ("http://127.0.0.1" or "http://[::1]") ||
            !value.StartsWith(authority + "/", StringComparison.Ordinal) || value.Contains('?')))
            throw InvalidManifest();
        if (origin && !value.Equals(authority, StringComparison.Ordinal))
            throw InvalidManifest();

        return uri;
    }

    internal OpenIddictApplicationDescriptor ToApplication()
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = ClientId,
            DisplayName = DisplayName,
            ApplicationType = Native ? ApplicationTypes.Native : ApplicationTypes.Web,
            ClientType = ClientTypes.Public,
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.ResponseTypes.Code
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange }
        };
        descriptor.RedirectUris.UnionWith(RedirectUris.Select(value => new Uri(value)));
        descriptor.Permissions.UnionWith(AllowedScopes.Select(scope => Permissions.Prefixes.Scope + scope));
        if (AllowRefresh)
            descriptor.Permissions.Add(Permissions.GrantTypes.RefreshToken);
        return descriptor;
    }

    private static InvalidOperationException InvalidManifest() =>
        new("Invalid managed authentication client manifest.");
}
