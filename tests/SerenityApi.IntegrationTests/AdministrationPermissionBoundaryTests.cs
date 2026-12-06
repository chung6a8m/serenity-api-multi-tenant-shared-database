using Microsoft.Data.SqlClient;
using SerenityApi.Sdk;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationPermissionBoundaryTests(AdministrationTwoRootsFixture fixture)
    : IClassFixture<AdministrationTwoRootsFixture>
{
    [Fact]
    public async Task DotnetSdkRoundTripsOneThousandLegacyUnicodePermissionsForBothOwnerTypes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var actor = await CreateUser(fixture, "permissions-root", allowRead: false);
        var target = await CreateUser(fixture, "permissions-limit-target", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(cancellationToken);
        using var seed = sql.CreateCommand();
        seed.CommandText = """
            UPDATE dbo.Users SET Username = 'RootFirst', NormalizedUsername = 'ROOTFIRST' WHERE UserId = @actor;
            INSERT dbo.Roles (RoleName) VALUES ('Permission limit role');
            DECLARE @roleId int = SCOPE_IDENTITY();
            CREATE TABLE #keys (PermissionKey nvarchar(100) NOT NULL);
            ;WITH numbers AS (
                SELECT TOP (1000) ROW_NUMBER() OVER (ORDER BY a.object_id, b.object_id) n
                FROM sys.all_objects a CROSS JOIN sys.all_objects b
            )
            INSERT #keys SELECT CONCAT('Legacy:', n, REPLICATE(N'界', 100 - LEN(CONCAT('Legacy:', n)))) FROM numbers;
            INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) SELECT @id, PermissionKey, 1 FROM #keys;
            INSERT dbo.RolePermissions (RoleId, PermissionKey) SELECT @roleId, PermissionKey FROM #keys;
            DROP TABLE #keys;
            SELECT @roleId;
            """;
        seed.Parameters.AddWithValue("@actor", actor.Id);
        seed.Parameters.AddWithValue("@id", target.Id);
        var roleId = Assert.IsType<int>(await seed.ExecuteScalarAsync(cancellationToken));

        using var browser = fixture.CreateClient();
        var authorize = AuthorizationRequest.Create(scope: "administration.read administration.write");
        var code = await GrantCode(browser, actor with { Username = "RootFirst" }, authorize);
        using var exchange = await ExchangeCode(browser, code, authorize.Verifier);
        using var response = await ReadJson(exchange);
        var token = response.RootElement.GetProperty("access_token").GetString()!;
        using var transport = new ApiTransport(fixture.CreateClient(), _ => ValueTask.FromResult(token));
        var api = new ApiClient(transport);
        var list = await api.AdminUserPermissionListAsync(new AdminUserIdRequest { UserId = target.Id }, cancellationToken);
        Assert.Equal(1000, list.Permissions.Length);
        var request = new AdminUserPermissionUpdateRequest
        {
            UserId = target.Id, Version = list.Version,
            Permissions = list.Permissions.Select(entry => new AdminPermissionOverride
            {
                PermissionKey = entry.PermissionKey, Granted = entry.Granted
            }).ToArray()
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(request).Length;
        Assert.InRange(bytes, 65537, 1024 * 1024);
        var preserved = await api.AdminUserPermissionUpdateAsync(request, cancellationToken);
        Assert.Equal(list.Version, preserved.Version);
        var changed = await api.AdminUserPermissionUpdateAsync(request with
        {
            Permissions = request.Permissions.Skip(1).ToArray()
        }, cancellationToken);
        Assert.NotEqual(preserved.Version, changed.Version);
        var stored = await api.AdminUserPermissionListAsync(new AdminUserIdRequest { UserId = target.Id }, cancellationToken);
        Assert.Equal(list.Permissions.Skip(1).Select(entry => entry.PermissionKey), stored.Permissions.Select(entry => entry.PermissionKey));

        var role = await api.AdminRolePermissionListAsync(new AdminRoleIdRequest { RoleId = roleId }, cancellationToken);
        Assert.Equal(1000, role.PermissionKeys.Length);
        var retainedRole = await api.AdminRolePermissionUpdateAsync(new AdminRolePermissionUpdateRequest
        {
            RoleId = roleId, Version = role.Version, PermissionKeys = role.PermissionKeys
        }, cancellationToken);
        Assert.Equal(role.Version, retainedRole.Version);
        var updatedRole = await api.AdminRolePermissionUpdateAsync(new AdminRolePermissionUpdateRequest
        {
            RoleId = roleId, Version = role.Version, PermissionKeys = role.PermissionKeys.Skip(1).ToArray()
        }, cancellationToken);
        Assert.NotEqual(role.Version, updatedRole.Version);
    }
}
