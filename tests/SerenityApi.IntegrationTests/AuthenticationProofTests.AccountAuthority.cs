using System.Net;
using Xunit;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    [Fact]
    public async Task CurrentCachedIdentityAndPermissionsCannotBypassAnUnavailableAccountAuthority()
    {
        var user = await CreateUser("authority-outage", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        using var tokens = await GrantTokenResponse(browser, user, OfflineWarehouseRead);
        var accessToken = RequiredToken(tokens.RootElement, Parameters.AccessToken);
        var refreshToken = RequiredToken(tokens.RootElement, Parameters.RefreshToken);
        using var initial = await List(api, accessToken);
        await AssertWarehouseResult(initial, user);
        using var initialForm = await browser.GetAsync("/Account/ChangePassword", Cancellation);
        Assert.Equal(HttpStatusCode.OK, initialForm.StatusCode);

        using var anonymous = await List(api, null);
        await AssertBearerChallenge(anonymous);

        await RenameSqlObjectAsync("dbo.Users", "UnavailableAccountAuthority");
        try
        {
            using var unavailable = await List(api, accessToken);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.False(unavailable.Headers.Contains("X-Test-User-Id"));
            using var apiError = await ReadJson(unavailable);
            Assert.Equal("SecurityAuthorityUnavailable", apiError.RootElement.GetProperty("Error").GetProperty("Code").GetString());

            using var refresh = await Refresh(api, refreshToken, WebProbeId);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, refresh.StatusCode);
            using var tokenError = await ReadJson(refresh);
            Assert.Equal(Errors.TemporarilyUnavailable, tokenError.RootElement.GetProperty(Parameters.Error).GetString());
            Assert.False(tokenError.RootElement.TryGetProperty(Parameters.AccessToken, out _));
            Assert.False(tokenError.RootElement.TryGetProperty(Parameters.RefreshToken, out _));

            using var authorize = await browser.GetAsync(AuthorizationRequest.Create().Path, Cancellation);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, authorize.StatusCode);
            Assert.Null(authorize.Headers.Location);

            using var passwordForm = await browser.GetAsync("/Account/ChangePassword", Cancellation);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, passwordForm.StatusCode);
        }
        finally
        {
            await RenameSqlObjectAsync("dbo.UnavailableAccountAuthority", "Users");
        }

        using var restored = await Refresh(api, refreshToken, WebProbeId);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        using var rotated = await ReadJson(restored);
        using var result = await List(api, RequiredToken(rotated.RootElement, Parameters.AccessToken));
        await AssertWarehouseResult(result, user);
    }

    [Fact]
    public async Task PermissionAuthorityOutageRemainsDistinctFromUnexpectedSqlFailure()
    {
        var user = await CreateUser("permission-authority-outage", allowRead: true);
        using var browser = fixture.CreateClient();
        var token = await GrantAccessToken(browser, user);
        using var api = fixture.CreateClient();
        using var initial = await List(api, token);
        await AssertWarehouseResult(initial, user);

        await RenameSqlObjectAsync("dbo.PermissionGeneration", "UnavailablePermissionAuthority");
        try
        {
            using var unavailable = await List(api, token);
            await AssertBoundaryError(unavailable, HttpStatusCode.ServiceUnavailable, "SecurityAuthorityUnavailable");
            Assert.Empty(unavailable.Headers.WwwAuthenticate);
            Assert.False(unavailable.Headers.Contains("X-Test-User-Id"));
        }
        finally
        {
            await RenameSqlObjectAsync("dbo.UnavailablePermissionAuthority", "PermissionGeneration");
        }
    }

    private async Task RenameSqlObjectAsync(string currentName, string newName)
    {
        await using var connection = await OpenSql();
        using var command = connection.CreateCommand();
        command.CommandText = "EXEC sys.sp_rename @currentName, @newName, 'OBJECT'";
        command.Parameters.AddWithValue("@currentName", currentName);
        command.Parameters.AddWithValue("@newName", newName);
        await command.ExecuteNonQueryAsync(Cancellation);
    }
}
