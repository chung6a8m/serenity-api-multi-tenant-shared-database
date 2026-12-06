using SerenityApi.Sdk;
using Xunit;

namespace SerenityApi.SdkTests;

public sealed class ManagedClientProfileTests
{
    [Fact]
    public void ProfileSeparatesAuthorityClientAndSubject()
    {
        ClientProfile Create(string authority, string clientId) => new(new Uri(authority), clientId,
            ["warehouse.read", "offline_access"], new Uri("http://127.0.0.1/callback"), ClientCallbackKind.Native);
        var profile = Create("https://api.example.test", "managed-a");
        Assert.Equal(profile.SessionPartition("20"), Create("https://API.example.test:443/", "managed-a").SessionPartition("20"));
        Assert.NotEqual(profile.SessionPartition("20"), profile.SessionPartition("21"));
        Assert.NotEqual(profile.SessionPartition("20"), Create("https://api.example.test", "managed-b").SessionPartition("20"));
        Assert.NotEqual(profile.SessionPartition("20"), Create("https://alt.example.test", "managed-a").SessionPartition("20"));
        Assert.Equal(new[] { "offline_access", "warehouse.read" }, profile.Scopes);
    }

    [Theory]
    [InlineData("http://api.example.test", "managed-a", "http://127.0.0.1/callback")]
    [InlineData("https://api.example.test/path", "managed-a", "http://127.0.0.1/callback")]
    [InlineData("https://api.example.test", "managed/a", "http://127.0.0.1/callback")]
    [InlineData("https://api.example.test", "managed-a", "http://localhost/callback")]
    [InlineData("https://api.example.test", "managed-a", "http://127.0.0.1:4174/callback")]
    public void ManagedNativeProfileRejectsInvalidConfiguration(string authority, string clientId, string callback) =>
        Assert.Throws<ArgumentException>(() => new ClientProfile(new Uri(authority), clientId, ["warehouse.read"],
            new Uri(callback), ClientCallbackKind.Native));
}
