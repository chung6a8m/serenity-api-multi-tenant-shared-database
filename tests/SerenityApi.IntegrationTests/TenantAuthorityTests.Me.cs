using Microsoft.Data.SqlClient;
using System.Net;
using System.Net.Http.Headers;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class TenantAuthorityTests
{
    [Fact]
    public async Task TenantProfileListsOnlyCurrentMembershipsAndNeverUsesLegacyPermissions()
    {
        var (a, b, aOnly, bOnly, both) = await Seed();
        using var browserA = fixture.CreateClient();
        using var browserB = fixture.CreateClient();
        using var browserBoth = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var tokenA = await Issue(browserA, aOnly, a);
        var tokenB = await Issue(browserB, bOnly, b);
        var bothA = await Issue(browserBoth, both, a);
        var requestB = Request(b);
        var codeB = await Consent(browserBoth, requestB);
        using var exchangeB = await ExchangeCode(browserBoth, codeB, requestB.Verifier, TenantClient);
        var bothB = await ReadPair(exchangeB);

        await AssertTenantProfile(api, tokenA.Access, aOnly.Id, a, [a]);
        await AssertTenantProfile(api, tokenB.Access, bOnly.Id, b, [b]);
        await AssertTenantProfile(api, bothA.Access, both.Id, a, [a, b]);
        await AssertTenantProfile(api, bothB.Access, both.Id, b, [a, b]);

        using var cookie = await browserA.GetAsync("/api/v2/me", Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, cookie.StatusCode);
        using var wrongTenant = await GetTenantProfile(api, tokenA.Access, b);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongTenant.StatusCode);
        using var legacy = fixture.CreateClient();
        using var wrongAudience = await GetTenantProfile(api, await GrantAccessToken(legacy, both));
        Assert.Equal(HttpStatusCode.Unauthorized, wrongAudience.StatusCode);

        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        await Sql(sql, "UPDATE dbo.TenantMemberships SET IsActive = 0 WHERE TenantId = @tenant AND UserId = @user;",
            new("@tenant", a), new("@user", both.Id));
        using var revoked = await GetTenantProfile(api, bothA.Access);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        await AssertTenantProfile(api, bothB.Access, both.Id, b, [b]);
    }

    private static async Task AssertTenantProfile(HttpClient client, string access, int user, Guid active, Guid[] expected)
    {
        using var response = await GetTenantProfile(client, access);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var json = await ReadJson(response);
        var body = json.RootElement;
        Assert.Equal(user.ToString(System.Globalization.CultureInfo.InvariantCulture), body.GetProperty("Subject").GetString());
        Assert.Equal(active, body.GetProperty("ActiveTenantId").GetGuid());
        Assert.True(body.GetProperty("MembershipRevision").GetInt64() >= 0);
        Assert.True(body.GetProperty("TenantRevision").GetInt64() >= 0);
        var tenants = body.GetProperty("Tenants").EnumerateArray().ToArray();
        Assert.Equal(expected.Order(), tenants.Select(tenant => tenant.GetProperty("TenantId").GetGuid()).Order());
        Assert.All(tenants, tenant => Assert.Equal(new[] { "Name", "TenantId" },
            tenant.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)));
        Assert.Empty(body.GetProperty("Permissions").EnumerateArray());
        Assert.Equal(new[] { "Me.Get", "TenantContext.Get", "Warehouse.List", "Warehouse.Lookup", "Warehouse.Retrieve" },
            body.GetProperty("Operations").EnumerateArray().Select(operation => operation.GetString()));
        RecordReceipt("tenant-profile", "http", new { response.StatusCode, NoStore = response.Headers.CacheControl?.NoStore, Body = body });
    }

    private static async Task<HttpResponseMessage> GetTenantProfile(HttpClient client, string access, Guid? assertion = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v2/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        if (assertion is { } tenant)
            request.Headers.Add(Header, tenant.ToString("D"));
        return await client.SendAsync(request, Cancellation);
    }
}
