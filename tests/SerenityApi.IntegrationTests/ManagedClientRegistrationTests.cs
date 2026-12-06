using Microsoft.Extensions.Configuration;
using SerenityApi.Authentication;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed class ManagedClientRegistrationTests
{
    [Fact]
    public void WebAndNativeManifestIsValidated()
    {
        var manifest = Read(
            ("0:ClientId", "managed-web"), ("0:Kind", "Web"),
            ("0:RedirectUris:0", "https://web.example.test/callback"),
            ("0:BrowserOrigins:0", "https://web.example.test"),
            ("0:AllowedScopes:0", "warehouse.read"), ("0:Enabled", "true"),
            ("1:ClientId", "managed-native"), ("1:Kind", "Native"),
            ("1:RedirectUris:0", "http://127.0.0.1/callback"),
            ("1:AllowedScopes:0", "warehouse.read"), ("1:Enabled", "true"));
        Assert.Equal(2, manifest.Count);
        Assert.Empty(manifest["managed-native"].BrowserOrigins);
        Assert.Contains("https://web.example.test", manifest["managed-web"].BrowserOrigins);
    }

    [Theory]
    [InlineData("ClientId", "SAPI-PROOF")]
    [InlineData("ClientId", "mtsd-tenant-proof")]
    [InlineData("ClientId", "MTSD-TENANT-PROOF")]
    [InlineData("Kind", "Confidential")]
    [InlineData("ClientSecret", "synthetic-marker")]
    [InlineData("AllowedScopes:0", "unknown")]
    [InlineData("RedirectUris:0", "https://web.example.test/callback#fragment")]
    [InlineData("BrowserOrigins:0", "https://web.example.test/path")]
    public void InvalidManifestIsRejected(string field, string value)
    {
        var settings = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["0:ClientId"] = "managed-web",
            ["0:Kind"] = "Web",
            ["0:RedirectUris:0"] = "https://web.example.test/callback",
            ["0:AllowedScopes:0"] = "warehouse.read",
            ["0:Enabled"] = "true"
        };
        settings["0:" + field] = value;
        Assert.Throws<InvalidOperationException>(() => Read(settings.Select(pair => (pair.Key, pair.Value)).ToArray()));
    }

    private static IReadOnlyDictionary<string, ManagedClientRegistration> Read(params (string Path, string Value)[] entries) =>
        ManagedClientRegistration.ReadManifest(new ConfigurationBuilder().AddInMemoryCollection(
            entries.Select(entry => new KeyValuePair<string, string?>("Authentication:Clients:" + entry.Path, entry.Value))).Build());
}
