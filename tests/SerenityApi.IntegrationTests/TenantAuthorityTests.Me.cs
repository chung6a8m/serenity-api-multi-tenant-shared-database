using Microsoft.Data.SqlClient;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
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

    [Fact]
    public async Task TenantProfileMatchesSqlAfterMembershipAndTenantAuthorityChanges()
    {
        var (a, b, _, _, both) = await Seed();
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        // Distinct, nonzero fixture values let the oracle detect swapped or constant fields.
        await Sql(sql, """
            UPDATE dbo.Tenants SET SecurityRevision = 7, PermissionRevision = 19 WHERE TenantId = @a;
            UPDATE dbo.Tenants SET SecurityRevision = 11, PermissionRevision = 23 WHERE TenantId = @b;
            UPDATE dbo.TenantMemberships SET SecurityRevision = 13 WHERE TenantId = @a AND UserId = @user;
            UPDATE dbo.TenantMemberships SET SecurityRevision = 17 WHERE TenantId = @b AND UserId = @user;
            """, new("@a", a), new("@b", b), new("@user", both.Id));

        using var browserA = fixture.CreateClient();
        using var browserB = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var tokenA = await Issue(browserA, both, a);
        var tokenB = await Issue(browserB, both, b);
        var initialA = await ReadProfileRevisions(sql, a, both.Id);
        var initialB = await ReadProfileRevisions(sql, b, both.Id);
        await AssertTenantProfile(api, tokenA.Access, both.Id, a, [a, b]);
        await AssertTenantProfile(api, tokenB.Access, both.Id, b, [a, b]);

        // Reactivation isolates the stale-revision check from rejection of inactive rows.
        await Sql(sql, """
            UPDATE dbo.TenantMemberships SET IsActive = 0 WHERE TenantId = @tenant AND UserId = @user;
            UPDATE dbo.TenantMemberships SET IsActive = 1 WHERE TenantId = @tenant AND UserId = @user;
            """, new("@tenant", a), new("@user", both.Id));
        var afterMembership = await ReadProfileRevisions(sql, a, both.Id);
        Assert.Equal(initialA with { Membership = initialA.Membership + 2 }, afterMembership);
        using var staleMembership = await GetTenantProfile(api, tokenA.Access);
        Assert.Equal(HttpStatusCode.Unauthorized, staleMembership.StatusCode);
        using var membershipRenewal = fixture.CreateClient();
        var renewedA = await Issue(membershipRenewal, both, a);
        await AssertTenantProfile(api, renewedA.Access, both.Id, a, [a, b]);
        await AssertTenantB();

        await Sql(sql, """
            UPDATE dbo.Tenants SET IsActive = 0 WHERE TenantId = @tenant;
            UPDATE dbo.Tenants SET IsActive = 1 WHERE TenantId = @tenant;
            """, new SqlParameter("@tenant", a));
        var afterTenant = await ReadProfileRevisions(sql, a, both.Id);
        Assert.Equal(afterMembership with { Tenant = afterMembership.Tenant + 2 }, afterTenant);
        using var staleTenant = await GetTenantProfile(api, renewedA.Access);
        Assert.Equal(HttpStatusCode.Unauthorized, staleTenant.StatusCode);
        using var tenantRenewal = fixture.CreateClient();
        var finalA = await Issue(tenantRenewal, both, a);
        await AssertTenantProfile(api, finalA.Access, both.Id, a, [a, b]);
        await AssertTenantB();

        async Task AssertTenantB()
        {
            Assert.Equal(initialB, await ReadProfileRevisions(sql, b, both.Id));
            await AssertTenantProfile(api, tokenB.Access, both.Id, b, [a, b]);
        }
    }

    private readonly record struct ProfileRevisions(long Tenant, long Membership, long Permission);

    private static async Task<ProfileRevisions> ReadProfileRevisions(SqlConnection sql, Guid tenant, int user)
    {
        using var command = sql.CreateCommand();
        command.CommandText = """
            SELECT t.SecurityRevision, m.SecurityRevision, t.PermissionRevision
            FROM dbo.Tenants t INNER JOIN dbo.TenantMemberships m ON m.TenantId = t.TenantId
            WHERE t.TenantId = @tenant AND m.UserId = @user;
            """;
        command.Parameters.AddWithValue("@tenant", tenant);
        command.Parameters.AddWithValue("@user", user);
        await using var row = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await row.ReadAsync(Cancellation));
        var revisions = new ProfileRevisions(row.GetInt64(0), row.GetInt64(1), row.GetInt64(2));
        Assert.False(await row.ReadAsync(Cancellation));
        RecordReceipt("tenant-profile-revisions", "sql", new { TenantId = tenant, UserId = user, Revisions = revisions });
        return revisions;
    }

    private static void AssertProfileRevisions(ProfileRevisions expected, JsonElement body)
    {
        Assert.Equal(expected.Tenant, body.GetProperty("TenantRevision").GetInt64());
        Assert.Equal(expected.Membership, body.GetProperty("MembershipRevision").GetInt64());
        Assert.Equal(expected.Permission, body.GetProperty("PermissionRevision").GetInt64());
    }

    private async Task AssertTenantProfile(HttpClient client, string access, int user, Guid active, Guid[] expected)
    {
        using var response = await GetTenantProfile(client, access);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var json = await ReadJson(response);
        var body = json.RootElement;
        Assert.Equal(user.ToString(System.Globalization.CultureInfo.InvariantCulture), body.GetProperty("Subject").GetString());
        Assert.Equal(active, body.GetProperty("ActiveTenantId").GetGuid());
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        AssertProfileRevisions(await ReadProfileRevisions(sql, active, user), body);
        var tenants = body.GetProperty("Tenants").EnumerateArray().ToArray();
        Assert.Equal(expected.Order(), tenants.Select(tenant => tenant.GetProperty("TenantId").GetGuid()).Order());
        Assert.All(tenants, tenant => Assert.Equal(new[] { "Name", "TenantId" },
            tenant.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)));
        Assert.Empty(body.GetProperty("Permissions").EnumerateArray());
        Assert.Equal(new[] { "Me.Get", "TenantContext.Get" },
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
