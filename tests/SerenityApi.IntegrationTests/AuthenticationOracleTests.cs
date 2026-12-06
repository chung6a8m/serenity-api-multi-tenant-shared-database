using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using Xunit.Sdk;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed class AuthenticationOracleTests
{
    private const int OriginalUserId = 101;
    private const int SuccessorUserId = 202;
    private const string CanonicalUsername = "renamed-user";

    private static readonly JsonSerializerOptions JsonOptions = new();
    private static readonly FixtureUser RenamedUser = new(OriginalUserId, CanonicalUsername, "");

    [Theory]
    [InlineData("202", "Warehouse:Read", "202")]
    [InlineData("101", "Warehouse:Other", "Warehouse:Other")]
    public async Task RenameOracleRejectsWrongSubjectOrPermission(string subject, string permission, string unexpected)
    {
        using var profile = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { Subject = subject, Permissions = new[] { permission } }, options: JsonOptions)
        };

        var failure = await Assert.ThrowsAsync<EqualException>(() => AssertRenamedProfile(profile, OriginalUserId));
        Assert.Contains(unexpected, failure.Message);
    }

    [Theory]
    [InlineData(SuccessorUserId, CanonicalUsername, "202")]
    [InlineData(OriginalUserId, "previous-username", "previous-username")]
    public async Task RenameOracleRejectsWrongNameIdentifierOrUsername(int userId, string username, string unexpected)
    {
        using var response = WarehouseResponse(userId, username);

        var failure = await Assert.ThrowsAsync<EqualException>(() => AssertWarehouseResult(response, RenamedUser));
        Assert.Contains(unexpected, failure.Message);
    }

    [Fact]
    public async Task RenameOracleRejectsARecordOutsideTheOriginalUserScope()
    {
        using var response = WarehouseResponse(OriginalUserId, CanonicalUsername, includeSuccessorRecord: true);

        await Assert.ThrowsAsync<SingleException>(() => AssertWarehouseResult(response, RenamedUser));
    }

    [Fact]
    public void LoginOracleRejectsACookieEvenWhenThePostReturnsBadRequest()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.BadRequest);
        response.Headers.Add("Set-Cookie", "SyntheticSession=placeholder");

        Assert.Throws<FalseException>(() => AssertAntiforgeryRejected(response));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void ConsentOracleRejectsAnUnexpectedAuthorizationOrAccessToken(int authorizations, int validAccessTokens)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.BadRequest);
        AssertAntiforgeryRejected(response);

        Assert.Throws<EqualException>(() => AssertConsentHasNoGrant(authorizations, validAccessTokens));
    }

    [Fact]
    public async Task LogoutOracleRejectsLostBearerAccessEvenWhenThePostReturnsBadRequest()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.BadRequest);
        AssertAntiforgeryRejected(response);
        using var subsequentRead = new HttpResponseMessage(HttpStatusCode.Unauthorized);

        var failure = await Assert.ThrowsAsync<EqualException>(() => AssertWarehouseResult(subsequentRead, RenamedUser));
        Assert.Contains(nameof(HttpStatusCode.Unauthorized), failure.Message);
    }

    private static HttpResponseMessage WarehouseResponse(int userId, string username, bool includeSuccessorRecord = false)
    {
        var entities = new List<object>
        {
            new { WarehouseId = "00000000-0000-4000-8000-000000000001", Code = "SAPI-DEMO", Name = "Synthetic Warehouse" }
        };
        if (includeSuccessorRecord)
            entities.Add(new { WarehouseId = "00000000-0000-4000-8000-000000000002", Code = "SUCCESSOR", Name = "Successor private warehouse" });

        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { Entities = entities }, options: JsonOptions)
        };
        response.Headers.Add("X-Test-User-Id", userId.ToString(CultureInfo.InvariantCulture));
        response.Headers.Add("X-Test-Username", username);
        return response;
    }
}
