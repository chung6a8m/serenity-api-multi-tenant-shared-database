using Microsoft.Data.SqlClient;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class TenantAuthorityTests
{
    [Fact]
    public async Task TenantAdminCanGrantAndRevokeOnlyInsideTheirOwnTenant()
    {
        var (a, b, aOnly, bOnly, both) = await Seed();
        using var adminBrowser = fixture.CreateClient();
        using var bothBrowser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var adminA = await Issue(adminBrowser, aOnly, a);
        var bothA = await Issue(bothBrowser, both, a);
        var requestB = Request(b);
        var codeB = await Consent(bothBrowser, requestB);
        using var exchangeB = await ExchangeCode(bothBrowser, codeB, requestB.Verifier, TenantClient);
        var bothB = await ReadPair(exchangeB);
        using var denied = await PostWarehouse(api, bothB.Access, "List", new { });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var foreignRole = Guid.NewGuid();
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        await Sql(sql, """
            INSERT dbo.TenantUserPermissions (TenantId, UserId, PermissionKey, Granted)
            VALUES (@a, @admin, N'Tenant:Admin', 1);
            INSERT dbo.TenantRoles (TenantId, RoleId, RoleName, NormalizedRoleName)
            VALUES (@b, @role, N'Tenant B only', N'TENANT B ONLY');
            INSERT dbo.TenantRolePermissions (TenantId, RoleId, PermissionKey) VALUES (@b, @role, N'Warehouse:Update');
            INSERT dbo.TenantUserRoles (TenantId, UserId, RoleId) VALUES (@b, @both, @role);
            """, new("@a", a), new("@b", b), new("@admin", aOnly.Id), new("@both", both.Id), new("@role", foreignRole));

        var initialA = await ReadProfileRevisions(sql, a, both.Id);
        var initialB = await ReadProfileRevisions(sql, b, both.Id);
        await AssertWarehousePermission(api, bothA.Access, initialA);
        await AssertTenantB();

        using var foreign = await PostTenantAdministration(api, adminA.Access, "Membership/SetRoles",
            new { UserId = both.Id, RoleIds = new[] { foreignRole } });
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        var crossTenantFk = await Assert.ThrowsAsync<SqlException>(() => Sql(sql,
            "INSERT dbo.TenantUserRoles (TenantId, UserId, RoleId) VALUES (@tenant, @user, @role);",
            new("@tenant", a), new("@user", both.Id), new("@role", foreignRole)));
        Assert.Equal(547, crossTenantFk.Number);
        using var members = await PostTenantAdministration(api, adminA.Access, "Membership/List", new { });
        Assert.Equal(HttpStatusCode.OK, members.StatusCode);
        using var memberBody = await ReadJson(members);
        Assert.Equal(new[] { aOnly.Id, both.Id }, memberBody.RootElement.GetProperty("Entities").EnumerateArray()
            .Select(entity => entity.GetProperty("UserId").GetInt32()));
        using var foreignMembership = await PostTenantAdministration(api, adminA.Access, "Membership/SetActive",
            new { UserId = bOnly.Id, IsActive = false });
        Assert.Equal(HttpStatusCode.NotFound, foreignMembership.StatusCode);
        using var platformKey = await PostTenantAdministration(api, adminA.Access, "Membership/SetPermissions",
            new { UserId = both.Id, Permissions = new[] { new { PermissionKey = "Administration:Security", Granted = true } } });
        Assert.Equal(HttpStatusCode.BadRequest, platformKey.StatusCode);
        using var createRole = await PostTenantAdministration(api, adminA.Access, "Role/Create", new { RoleName = "Reader" });
        Assert.Equal(HttpStatusCode.OK, createRole.StatusCode);
        using var roleBody = await ReadJson(createRole);
        var roleA = roleBody.RootElement.GetProperty("RoleId").GetGuid();
        using var grants = await PostTenantAdministration(api, adminA.Access, "Role/SetPermissions",
            new { RoleId = roleA, PermissionKeys = new[] { "Warehouse:Read" } });
        Assert.Equal(HttpStatusCode.OK, grants.StatusCode);
        using var assigned = await PostTenantAdministration(api, adminA.Access, "Membership/SetRoles",
            new { UserId = both.Id, RoleIds = new[] { roleA } });
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        var afterGrant = await ReadProfileRevisions(sql, a, both.Id);
        Assert.Equal(initialA with { Permission = initialA.Permission + 3 }, afterGrant);
        await AssertWarehousePermission(api, bothA.Access, afterGrant, "Warehouse:Read");
        await AssertTenantB();

        using var directDeny = await PostTenantAdministration(api, adminA.Access, "Membership/SetPermissions",
            new { UserId = both.Id, Permissions = new[] { new { PermissionKey = "Warehouse:Read", Granted = false } } });
        Assert.Equal(HttpStatusCode.OK, directDeny.StatusCode);
        var afterDeny = await ReadProfileRevisions(sql, a, both.Id);
        Assert.Equal(afterGrant with { Permission = afterGrant.Permission + 1 }, afterDeny);
        await AssertWarehousePermission(api, bothA.Access, afterDeny);
        await AssertTenantB();

        using var removeDeny = await PostTenantAdministration(api, adminA.Access, "Membership/SetPermissions",
            new { UserId = both.Id, Permissions = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.OK, removeDeny.StatusCode);
        var afterRemovingDeny = await ReadProfileRevisions(sql, a, both.Id);
        Assert.Equal(afterDeny with { Permission = afterDeny.Permission + 1 }, afterRemovingDeny);
        await AssertWarehousePermission(api, bothA.Access, afterRemovingDeny, "Warehouse:Read");

        using var revokeGrant = await PostTenantAdministration(api, adminA.Access, "Role/SetPermissions",
            new { RoleId = roleA, PermissionKeys = Array.Empty<string>() });
        Assert.Equal(HttpStatusCode.OK, revokeGrant.StatusCode);
        var afterRevoke = await ReadProfileRevisions(sql, a, both.Id);
        Assert.Equal(afterRemovingDeny with { Permission = afterRemovingDeny.Permission + 1 }, afterRevoke);
        await AssertWarehousePermission(api, bothA.Access, afterRevoke);
        await AssertTenantB();

        using var unauthorizedAdmin = await PostTenantAdministration(api, bothA.Access, "Role/List", new { });
        Assert.Equal(HttpStatusCode.Forbidden, unauthorizedAdmin.StatusCode);
        using var reactivation = await PostTenantAdministration(api, adminA.Access, "Membership/SetActive",
            new { UserId = aOnly.Id, IsActive = false });
        Assert.Equal(HttpStatusCode.Forbidden, reactivation.StatusCode);
        using var revokeMembership = await PostTenantAdministration(api, adminA.Access, "Membership/SetActive",
            new { UserId = both.Id, IsActive = false });
        Assert.Equal(HttpStatusCode.OK, revokeMembership.StatusCode);
        using var revokedProfile = await GetTenantProfile(api, bothA.Access);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedProfile.StatusCode);
        await AssertTenantB();
        using var revision = sql.CreateCommand();
        revision.CommandText = """
            SELECT PermissionRevision, (SELECT COUNT(*) FROM dbo.TenantAdministrationAudit a WHERE a.TenantId=t.TenantId)
            FROM dbo.Tenants t WHERE TenantId IN (@a, @b) ORDER BY Code;
            """;
        revision.Parameters.AddRange(new SqlParameter[] { new("@a", a), new("@b", b) });
        await using var rows = await revision.ExecuteReaderAsync(Cancellation);
        Assert.True(await rows.ReadAsync(Cancellation));
        Assert.Equal((7L, 7), (rows.GetInt64(0), rows.GetInt32(1)));
        Assert.True(await rows.ReadAsync(Cancellation));
        Assert.Equal((0L, 0), (rows.GetInt64(0), rows.GetInt32(1)));
        Assert.False(await rows.ReadAsync(Cancellation));

        async Task AssertTenantB()
        {
            Assert.Equal(initialB, await ReadProfileRevisions(sql, b, both.Id));
            await AssertWarehousePermission(api, bothB.Access, initialB, "Warehouse:Update");
        }
    }

    private static async Task AssertWarehousePermission(HttpClient api, string access, ProfileRevisions revisions,
        params string[] permissions)
    {
        var granted = permissions.Contains("Warehouse:Read", StringComparer.Ordinal);
        using var profile = await GetTenantProfile(api, access);
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        using var json = await ReadJson(profile);
        AssertProfileRevisions(revisions, json.RootElement);
        Assert.Equal(permissions, json.RootElement.GetProperty("Permissions").EnumerateArray()
            .Select(permission => permission.GetString()));
        Assert.Equal(granted, json.RootElement.GetProperty("Operations").EnumerateArray()
            .Any(operation => operation.GetString() == "Warehouse.List"));
        using var list = await PostWarehouse(api, access, "List", new { });
        Assert.Equal(granted ? HttpStatusCode.OK : HttpStatusCode.Forbidden, list.StatusCode);
        RecordReceipt("tenant-permission", "http", new { Granted = granted, Status = (int)list.StatusCode, Body = json.RootElement });
    }

    private static async Task<HttpResponseMessage> PostTenantAdministration(HttpClient api, string access, string route, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v2/Administration/" + route)
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", access) },
            Content = JsonContent.Create(body, options: JsonSerializerOptions.Default)
        };
        return await api.SendAsync(request, Cancellation);
    }

    private static Task SeedWarehousePermissions(SqlConnection sql, Guid a, Guid b, int userId) => Sql(sql, """
        INSERT dbo.TenantUserPermissions (TenantId, UserId, PermissionKey, Granted)
        SELECT t.TenantId, @userId, p.PermissionKey, 1
        FROM (VALUES (@a), (@b)) t(TenantId)
        CROSS JOIN (VALUES (N'Warehouse:Read'), (N'Warehouse:Create'), (N'Warehouse:Update'), (N'Warehouse:Delete')) p(PermissionKey);
        """, new("@a", a), new("@b", b), new("@userId", userId));
}
