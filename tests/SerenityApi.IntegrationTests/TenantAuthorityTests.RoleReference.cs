using Microsoft.Data.SqlClient;
using System.Net;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class TenantAuthorityTests
{
    [Fact]
    public async Task RoleReferenceAndLookupNeverReuseAnotherTenantOrStalePrivilege()
    {
        var (a, b, _, _, both) = await Seed();
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var tokenA = await Issue(browser, both, a);
        var requestB = Request(b);
        var codeB = await Consent(browser, requestB);
        using var exchangeB = await ExchangeCode(browser, codeB, requestB.Verifier, TenantClient);
        var tokenB = await ReadPair(exchangeB);
        var sharedId = Guid.NewGuid();
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        await Sql(sql, """
            INSERT dbo.TenantUserPermissions (TenantId, UserId, PermissionKey, Granted)
            VALUES (@a, @user, N'Tenant:Admin', 1), (@b, @user, N'Tenant:Admin', 1);
            INSERT dbo.TenantRoles (TenantId, RoleId, RoleName, NormalizedRoleName)
            VALUES (@a, @role, N'Tenant A label', N'TENANT A LABEL'), (@b, @role, N'Tenant B label', N'TENANT B LABEL');
            """, new("@a", a), new("@b", b), new("@user", both.Id), new("@role", sharedId));

        var revisionB = await AssertRoleSnapshot(api, tokenB.Access, null, ["Tenant B label"]);
        var revisionA = await AssertRoleSnapshot(api, tokenA.Access, revisionB, ["Tenant A label"]);
        Assert.NotEqual(revisionA, revisionB);
        Assert.Equal(revisionA, await AssertRoleSnapshot(api, tokenA.Access, revisionA, []));
        using var lookup = await PostTenantAdministration(api, tokenA.Access, "Role/Lookup", new { Search = "Tenant B" });
        Assert.Equal(HttpStatusCode.OK, lookup.StatusCode);
        using var lookupBody = await ReadJson(lookup);
        Assert.Empty(lookupBody.RootElement.GetProperty("Entities").EnumerateArray());
        using var injected = await PostTenantAdministration(api, tokenA.Access, "Role/Lookup", new { TenantId = b });
        Assert.Equal(HttpStatusCode.BadRequest, injected.StatusCode);
        using var added = await PostTenantAdministration(api, tokenA.Access, "Role/Create", new { RoleName = "Tenant A second" });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        Assert.NotEqual(revisionA, await AssertRoleSnapshot(api, tokenA.Access, revisionA, ["Tenant A label", "Tenant A second"]));
        Assert.Equal(revisionB, await AssertRoleSnapshot(api, tokenB.Access, revisionB, []));
        await Sql(sql, """
            INSERT dbo.TenantRoles (TenantId, RoleId, RoleName, NormalizedRoleName)
            SELECT TOP (499) @tenant, NEWID(), CONCAT(N'Extra ', ROW_NUMBER() OVER (ORDER BY a.object_id, b.object_id)),
                CONCAT(N'EXTRA ', ROW_NUMBER() OVER (ORDER BY a.object_id, b.object_id))
            FROM sys.objects a CROSS JOIN sys.objects b;
            """, new SqlParameter("@tenant", a));
        using var tooLarge = await PostTenantAdministration(api, tokenA.Access, "Role/Reference", new { });
        Assert.Equal(HttpStatusCode.Conflict, tooLarge.StatusCode);
        using var bounded = await PostTenantAdministration(api, tokenA.Access, "Role/Lookup", new { Take = 1 });
        Assert.Equal(HttpStatusCode.OK, bounded.StatusCode);
        using var boundedBody = await ReadJson(bounded);
        Assert.Single(boundedBody.RootElement.GetProperty("Entities").EnumerateArray());
        Assert.True(boundedBody.RootElement.GetProperty("More").GetBoolean());
        Assert.Equal(revisionB, await AssertRoleSnapshot(api, tokenB.Access, revisionB, []));

        await Sql(sql, "DELETE dbo.TenantUserPermissions WHERE TenantId = @tenant AND UserId = @user AND PermissionKey = N'Tenant:Admin';",
            new("@tenant", a), new("@user", both.Id));
        using var revoked = await PostTenantAdministration(api, tokenA.Access, "Role/Reference", new { KnownRevision = revisionA });
        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        Assert.Equal(revisionB, await AssertRoleSnapshot(api, tokenB.Access, revisionB, []));
        await Sql(sql, "UPDATE dbo.TenantMemberships SET IsActive = 0 WHERE TenantId = @tenant AND UserId = @user;",
            new("@tenant", b), new("@user", both.Id));
        using var inactive = await PostTenantAdministration(api, tokenB.Access, "Role/Reference", new { KnownRevision = revisionB });
        Assert.Equal(HttpStatusCode.Unauthorized, inactive.StatusCode);
        await Sql(sql, "UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @user;", new SqlParameter("@user", both.Id));
        using var disabled = await PostTenantAdministration(api, tokenA.Access, "Role/Lookup", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, disabled.StatusCode);
    }

    private static async Task<string> AssertRoleSnapshot(HttpClient api, string access, string? knownRevision, string[] names)
    {
        using var response = await PostTenantAdministration(api, access, "Role/Reference", new { KnownRevision = knownRevision });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var json = await ReadJson(response);
        var body = json.RootElement;
        Assert.Equal(names, body.GetProperty("Entities").EnumerateArray().Select(role => role.GetProperty("RoleName").GetString()));
        Assert.Equal(names.Length == 0, body.GetProperty("Unchanged").GetBoolean());
        RecordReceipt("tenant-role-reference", "http", new { Status = (int)response.StatusCode, Body = body });
        return body.GetProperty("Revision").GetString()!;
    }
}
