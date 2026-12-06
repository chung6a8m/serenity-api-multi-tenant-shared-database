using System.Globalization;
using System.Net;
using SerenityApi.Sdk;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    [Fact]
    public async Task GeneratedDotnetClientListsAndRevokesSessionsThroughTheHost()
    {
        var user = await CreateUser("sdk-sessions", allowRead: true);
        using var firstLogin = fixture.CreateClient();
        using var secondLogin = fixture.CreateClient();
        var firstToken = await GrantAccessToken(firstLogin, user);
        var secondToken = await GrantAccessToken(secondLogin, user);
        using var firstTransport = new ApiTransport(fixture.CreateClient(), _ => ValueTask.FromResult(firstToken));
        using var secondTransport = new ApiTransport(fixture.CreateClient(), _ => ValueTask.FromResult(secondToken));
        var first = new ApiClient(firstTransport);
        var second = new ApiClient(secondTransport);

        var profile = await first.GetMeAsync(Cancellation);
        Assert.Equal(user.Id.ToString(CultureInfo.InvariantCulture), profile.Subject);
        Assert.Equal(["Warehouse:Read"], profile.Permissions);
        Assert.Contains("WarehouseList", profile.Operations);
        var old = await firstTransport.SendAsync<MeResponseV12>("GET", "/api/v1/me", cancellationToken: Cancellation);
        Assert.Equal(profile.Subject, old.Subject);
        Assert.Equal(profile.Permissions, old.Permissions);
        var listed = await first.ListSessionsAsync(Cancellation);
        Assert.Equal(2, listed.Entities.Length);
        var current = Assert.Single(listed.Entities, entry => entry.IsCurrent);
        var other = Assert.Single(listed.Entities, entry => !entry.IsCurrent);

        await first.RevokeSessionAsync(new RevokeSessionInput { SessionId = other.SessionId }, Cancellation);
        var remaining = await first.ListSessionsAsync(Cancellation);
        Assert.Equal(current.SessionId, Assert.Single(remaining.Entities).SessionId);
        await AssertUnauthorized(second);

        await first.RevokeAllSessionsAsync(new RevokeAllSessionsInput(), Cancellation);
        await AssertUnauthorized(first);
    }

    private sealed record MeResponseV12(string Subject, string DisplayName, string[] Permissions);

    private static async Task AssertUnauthorized(ApiClient client)
    {
        var error = await Assert.ThrowsAsync<ApiError>(() => client.ListSessionsAsync(Cancellation));
        Assert.Equal(HttpStatusCode.Unauthorized, error.Status);
        Assert.Equal("NotLoggedIn", error.ServiceError?.Code);
        Assert.Contains("Bearer", error.WwwAuthenticate, StringComparison.OrdinalIgnoreCase);
    }
}
