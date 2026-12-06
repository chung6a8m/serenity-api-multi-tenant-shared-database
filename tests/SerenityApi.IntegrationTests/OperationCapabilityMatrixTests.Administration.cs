using System.Net;
using Microsoft.Data.SqlClient;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class OperationCapabilityMatrixTests
{
    private const string Security = "Administration:Security";
    private const string Credentials = "Administration:Credentials";
    private const string WarehouseRead = "Warehouse:Read";
    private const string AdminRead = "administration.read";
    private const string AdminReadWrite = "administration.read administration.write";

    private enum AdminTier { Read, Write, Credentials }

    private sealed record AdminOperation(string Id, string Route, AdminTier Tier, object Payload);

    [Fact]
    public async Task AdministrationCapabilitiesMatchEveryPublishedOperationAndItsPrerequisites()
    {
        var root = await CreateUser(fixture, "RootFirst", allowRead: false, exactUsername: true);
        var delegated = await CreateUser(fixture, "admin-matrix-security", allowRead: false);
        await GrantPermissions(delegated.Id, [Security, WarehouseRead]);
        var credentialAdmin = await CreateUser(fixture, "admin-matrix-credential", allowRead: false);
        await GrantPermissions(credentialAdmin.Id, [Security, Credentials, WarehouseRead]);
        var credentialsWithoutSecurity = await CreateUser(fixture, "admin-matrix-no-security", allowRead: false);
        await GrantPermissions(credentialsWithoutSecurity.Id, [Credentials]);
        var profiles = new[]
        {
            (Name: "read-only", Scopes: AdminRead, Actor: delegated, Grants: new[] { Security, WarehouseRead }, Security: true, Credentials: false, Read: true, Write: false),
            (Name: "read-only-with-credentials", Scopes: AdminRead, Actor: credentialAdmin, Grants: new[] { Security, Credentials, WarehouseRead }, Security: true, Credentials: true, Read: true, Write: false),
            (Name: "security-without-credentials", Scopes: AdminReadWrite, Actor: delegated, Grants: new[] { Security, WarehouseRead }, Security: true, Credentials: false, Read: true, Write: true),
            (Name: "security-with-credentials", Scopes: AdminReadWrite, Actor: credentialAdmin, Grants: new[] { Security, Credentials, WarehouseRead }, Security: true, Credentials: true, Read: true, Write: true),
            (Name: "needs-security", Scopes: AdminReadWrite, Actor: credentialsWithoutSecurity, Grants: new[] { Credentials }, Security: false, Credentials: true, Read: true, Write: true),
            (Name: "superadmin-without-admin-scope", Scopes: "warehouse.write", Actor: root, Grants: new[] { "SuperAdmin" }, Security: true, Credentials: true, Read: false, Write: false),
            (Name: "superadmin-with-write-only", Scopes: "administration.write", Actor: root, Grants: new[] { "SuperAdmin" }, Security: true, Credentials: true, Read: false, Write: true),
            (Name: "superadmin-with-both-scopes", Scopes: AdminReadWrite, Actor: root, Grants: new[] { "SuperAdmin" }, Security: true, Credentials: true, Read: true, Write: true)
        };
        var receipts = new List<CapabilityReceipt>();
        try
        {
            foreach (var profile in profiles)
            {
                using var api = await SignIn(profile.Actor, profile.Scopes);
                var operations = await ReadOperations(api);
                var expectedIds = BearerOperations.ToList();
                var cases = await PrepareAdministrationCases();
                Assert.Equal(23, cases.Length);
                foreach (var test in cases)
                {
                    var allowed = profile.Security && profile.Read &&
                        (test.Tier == AdminTier.Read ||
                            profile.Write && (test.Tier == AdminTier.Write || profile.Credentials));
                    if (allowed)
                        expectedIds.Add(test.Id);
                    using var response = await Post(api, "Administration/" + test.Route, test.Payload);
                    receipts.Add(await Measure("administration", profile.Name, profile.Scopes, profile.Grants,
                        test.Id, allowed, operations, response));
                }
                Assert.Equal(expectedIds.Order(StringComparer.Ordinal), operations);
            }

            using var delegatedApi = await SignIn(delegated, AdminReadWrite);
            var delegatedOperations = await ReadOperations(delegatedApi);
            var target = await SeedAdminUser();
            var rootVersion = await UserVersion(root.Id);
            await AssertRestricted("target", "AdminUserUpdate", "User/Update",
                new { UserId = root.Id, Version = rootVersion, Entity = new { DisplayName = "Protected root" } },
                HttpStatusCode.Forbidden, "ProtectedAccount");
            await AssertRestricted("payload", "AdminUserUpdate", "User/Update",
                new { target.UserId, target.Version, Entity = new { Email = "matrix@example.test" } },
                HttpStatusCode.Forbidden, "AccessDenied");
            await AssertRestricted("grant", "AdminUserPermissionUpdate", "UserPermission/Update",
                new { target.UserId, target.Version, Permissions = new[] { new { PermissionKey = Credentials, Granted = true } } },
                HttpStatusCode.Forbidden, "PermissionGrantDenied");
            await AssertRestricted("optimistic-concurrency", "AdminUserUpdate", "User/Update",
                new { target.UserId, Version = Guid.NewGuid(), Entity = new { DisplayName = "Stale edit" } },
                HttpStatusCode.Conflict, "AdministrationVersionConflict");
            Assert.Equal(target.Version, await UserVersion(target.UserId));

            async Task AssertRestricted(string restriction, string operation, string route, object payload,
                HttpStatusCode status, string error)
            {
                using var response = await Post(delegatedApi, "Administration/" + route, payload);
                receipts.Add(await Measure("administration", restriction, AdminReadWrite, [Security, WarehouseRead],
                    operation, allowed: true, delegatedOperations, response, status, error));
            }
        }
        finally
        {
            WriteReceipt("administration.json", receipts);
        }
        Assert.All(receipts, AssertReceipt);
    }

    [Fact]
    public async Task MatrixInventoryMatchesPublishedOpenApiOperations()
    {
        var administration = AdministrationCases(default, default, default, default, default, default, default, default, default);
        using var client = fixture.CreateClient();
        using var response = await client.GetAsync("/openapi/api-v1.json", Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReadJson(response);
        var paths = document.RootElement.GetProperty("paths");
        foreach (var operation in administration)
        {
            var published = paths.GetProperty("/api/v1/Administration/" + operation.Route).GetProperty("post");
            Assert.Equal(operation.Id, published.GetProperty("operationId").GetString());
        }
        foreach (var (warehouse, _) in WarehouseOperations)
        {
            var published = paths.GetProperty("/api/v1/Warehouse/" + warehouse).GetProperty("post");
            Assert.Equal("Warehouse" + warehouse, published.GetProperty("operationId").GetString());
        }
        var actualIds = paths.EnumerateObject().SelectMany(path => path.Value.EnumerateObject())
            .Select(method => method.Value.GetProperty("operationId").GetString()).Order(StringComparer.Ordinal);
        var expectedIds = administration.Select(operation => operation.Id)
            .Concat(WarehouseOperations.Select(operation => "Warehouse" + operation.Name))
            .Concat(BearerOperations).Order(StringComparer.Ordinal);
        Assert.Equal(expectedIds, actualIds);
    }

    private async Task<AdminOperation[]> PrepareAdministrationCases()
    {
        var target = await SeedAdminUser();
        var deleteTarget = await SeedAdminUser();
        var passwordTarget = await SeedAdminUser();
        var membershipTarget = await SeedAdminUser();
        var permissionTarget = await SeedAdminUser();
        var role = await SeedRole();
        var deleteRole = await SeedRole();
        var assignRole = await SeedRole();
        var permissionRole = await SeedRole();
        return AdministrationCases(target, deleteTarget, passwordTarget, membershipTarget, permissionTarget,
            role, deleteRole, assignRole, permissionRole);
    }

    private static AdminOperation[] AdministrationCases(
        (int UserId, Guid Version) target, (int UserId, Guid Version) deleteTarget,
        (int UserId, Guid Version) passwordTarget, (int UserId, Guid Version) membershipTarget,
        (int UserId, Guid Version) permissionTarget, (int RoleId, Guid Version) role,
        (int RoleId, Guid Version) deleteRole, (int RoleId, Guid Version) assignRole, (int RoleId, Guid Version) permissionRole) =>
        [
            new("AdminUserList", "User/List", AdminTier.Read, new { }),
            new("AdminUserRetrieve", "User/Retrieve", AdminTier.Read, new { target.UserId }),
            new("AdminRoleList", "Role/List", AdminTier.Read, new { }),
            new("AdminRoleLookup", "Role/Lookup", AdminTier.Read, new { }),
            new("AdminRoleReference", "Role/Reference", AdminTier.Read, new { }),
            new("AdminRoleRetrieve", "Role/Retrieve", AdminTier.Read, new { role.RoleId }),
            new("AdminUserRoleList", "UserRole/List", AdminTier.Read, new { target.UserId }),
            new("AdminUserPermissionList", "UserPermission/List", AdminTier.Read, new { target.UserId }),
            new("AdminUserPermissionListRolePermissions", "UserPermission/ListRolePermissions", AdminTier.Read, new { target.UserId }),
            new("AdminRolePermissionList", "RolePermission/List", AdminTier.Read, new { role.RoleId }),
            new("AdminUserPermissionEffective", "UserPermission/Effective", AdminTier.Read, new { target.UserId }),
            new("AdminPermissionList", "Permission/List", AdminTier.Read, new { }),
            new("AdminPermissionTree", "Permission/Tree", AdminTier.Read, new { }),
            new("AdminUserCreate", "User/Create", AdminTier.Credentials,
                new { Username = "matrix-" + Guid.NewGuid().ToString("N"), DisplayName = "Matrix create", InitialPassword = SyntheticPassword() }),
            new("AdminUserUpdate", "User/Update", AdminTier.Write,
                new { target.UserId, target.Version, Entity = new { DisplayName = "Matrix update" } }),
            new("AdminUserSetPassword", "User/SetPassword", AdminTier.Credentials,
                new { passwordTarget.UserId, passwordTarget.Version, NewPassword = SyntheticPassword() }),
            new("AdminUserDelete", "User/Delete", AdminTier.Write, new { deleteTarget.UserId, deleteTarget.Version }),
            new("AdminRoleCreate", "Role/Create", AdminTier.Write, new { RoleName = NewRoleName() }),
            new("AdminRoleUpdate", "Role/Update", AdminTier.Write, new { role.RoleId, role.Version, Entity = new { RoleName = NewRoleName() } }),
            new("AdminRoleDelete", "Role/Delete", AdminTier.Write, new { deleteRole.RoleId, deleteRole.Version }),
            new("AdminUserRoleUpdate", "UserRole/Update", AdminTier.Write,
                new { membershipTarget.UserId, membershipTarget.Version, RoleIds = new[] { assignRole.RoleId } }),
            new("AdminUserPermissionUpdate", "UserPermission/Update", AdminTier.Write,
                new { permissionTarget.UserId, permissionTarget.Version, Permissions = new[] { new { PermissionKey = WarehouseRead, Granted = true } } }),
            new("AdminRolePermissionUpdate", "RolePermission/Update", AdminTier.Write,
                new { permissionRole.RoleId, permissionRole.Version, PermissionKeys = new[] { WarehouseRead } })
        ];

    private static string NewRoleName() => "Matrix role " + Guid.NewGuid().ToString("N")[..20];
    private static string SyntheticPassword() => "Aa1!" + Guid.NewGuid().ToString("N");

    private async Task<(int UserId, Guid Version)> SeedAdminUser()
    {
        var user = await CreateUser(fixture, "matrix-target", allowRead: false);
        return (user.Id, await UserVersion(user.Id));
    }

    private async Task<Guid> UserVersion(int id)
    {
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using var command = sql.CreateCommand();
        command.CommandText = "SELECT Version FROM dbo.Users WHERE UserId = @id;";
        command.Parameters.AddWithValue("@id", id);
        return Assert.IsType<Guid>(await command.ExecuteScalarAsync(Cancellation));
    }

    private async Task<(int RoleId, Guid Version)> SeedRole()
    {
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using var command = sql.CreateCommand();
        command.CommandText = """
            INSERT dbo.Roles (RoleName) VALUES (@name);
            SELECT RoleId, Version FROM dbo.Roles WHERE RoleId = CONVERT(int, SCOPE_IDENTITY());
            """;
        command.Parameters.AddWithValue("@name", NewRoleName());
        await using var row = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await row.ReadAsync(Cancellation));
        return (row.GetInt32(0), row.GetGuid(1));
    }
}
