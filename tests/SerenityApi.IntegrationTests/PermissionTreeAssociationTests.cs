using Microsoft.Data.SqlClient;
using SerenityApi.Sdk;
using System.Net;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class PermissionTreeAssociationTests(AdministrationTwoRootsFixture fixture)
    : IClassFixture<AdministrationTwoRootsFixture>
{
    [Fact]
    public async Task FullReplacementPreservesRetiredAssignmentsUntilAnAuthorizedVersionedRemoval()
    {
        const string retired = "Legacy:Retired";
        const string warehouseRead = "Warehouse:Read";
        var cancellation = TestContext.Current.CancellationToken;
        var delegated = await CreateUser(fixture, "tree-delegated", allowRead: true);
        var root = await CreateUser(fixture, "RootFirst", allowRead: false, exactUsername: true);
        var owner = await CreateUser(fixture, "tree-association-owner", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(cancellation);
        int roleId;
        using (var seed = sql.CreateCommand())
        {
            seed.CommandText = """
                INSERT dbo.Roles (RoleName) VALUES ('Tree association fixture');
                DECLARE @roleId int = SCOPE_IDENTITY();
                INSERT dbo.UserRoles (UserId, RoleId) VALUES (@owner, @roleId);
                INSERT dbo.RolePermissions (RoleId, PermissionKey) VALUES (@roleId, @retired), (@roleId, @read);
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
                VALUES (@owner, @retired, 1), (@owner, @read, 0), (@delegated, 'Administration:Security', 1);
                SELECT @roleId;
                """;
            seed.Parameters.AddWithValue("@owner", owner.Id);
            seed.Parameters.AddWithValue("@delegated", delegated.Id);
            seed.Parameters.AddWithValue("@retired", retired);
            seed.Parameters.AddWithValue("@read", warehouseRead);
            roleId = (int)(await seed.ExecuteScalarAsync(cancellation))!;
        }

        using var delegatedTransport = await SignIn(delegated);
        using var rootTransport = await SignIn(root);
        var api = new ApiClient(delegatedTransport);
        var rootApi = new ApiClient(rootTransport);
        var user = new AdminUserIdRequest { UserId = owner.Id };
        var role = new AdminRoleIdRequest { RoleId = roleId };
        var beforeAudit = await AuditCount();
        var catalog = await api.AdminPermissionTreeAsync(new(), cancellation);
        Assert.DoesNotContain(Flatten(catalog.Roots), node => node.Key == retired);
        Assert.Single(catalog.Roots, node => node.Key == "Warehouse:" && node.IsGroup);
        var direct = await api.AdminUserPermissionListAsync(user, cancellation);
        var grants = await api.AdminRolePermissionListAsync(role, cancellation);
        Assert.Equal([retired, warehouseRead], grants.PermissionKeys);
        Assert.Equal([(retired, true), (warehouseRead, false)], direct.Permissions
            .Select(entry => (entry.PermissionKey, entry.Granted)));
        Assert.Equal(grants.PermissionKeys, (await api.AdminUserPermissionListRolePermissionsAsync(user, cancellation)).PermissionKeys);
        Assert.DoesNotContain(warehouseRead, (await api.AdminUserPermissionEffectiveAsync(user, cancellation)).Permissions);

        var userReplace = new AdminUserPermissionUpdateRequest
        {
            UserId = user.UserId, Version = direct.Version,
            Permissions = direct.Permissions.Select(entry => new AdminPermissionOverride
            {
                PermissionKey = entry.PermissionKey, Granted = entry.Granted
            }).ToArray()
        };
        var roleReplace = new AdminRolePermissionUpdateRequest
        {
            RoleId = role.RoleId, Version = grants.Version, PermissionKeys = grants.PermissionKeys
        };
        Assert.Equal(direct.Version, (await rootApi.AdminUserPermissionUpdateAsync(userReplace, cancellation)).Version);
        Assert.Equal(grants.Version, (await rootApi.AdminRolePermissionUpdateAsync(roleReplace, cancellation)).Version);

        var userRemove = userReplace with { Permissions = [userReplace.Permissions.Single(entry => entry.PermissionKey == warehouseRead)] };
        var roleRemove = roleReplace with { PermissionKeys = [warehouseRead] };
        await Denied(HttpStatusCode.Forbidden, "PermissionGrantDenied", () => api.AdminUserPermissionUpdateAsync(userRemove, cancellation));
        await Denied(HttpStatusCode.Forbidden, "PermissionGrantDenied", () => api.AdminRolePermissionUpdateAsync(roleRemove, cancellation));
        await Denied(HttpStatusCode.Conflict, "AdministrationVersionConflict",
            () => rootApi.AdminUserPermissionUpdateAsync(userRemove with { Version = Guid.NewGuid() }, cancellation));
        await Denied(HttpStatusCode.Conflict, "AdministrationVersionConflict",
            () => rootApi.AdminRolePermissionUpdateAsync(roleRemove with { Version = Guid.NewGuid() }, cancellation));
        foreach (var unlisted in new[] { "Warehouse:", "Legacy:NeverRegistered" })
        {
            await Denied(HttpStatusCode.BadRequest, "PermissionNotListed", () => rootApi.AdminUserPermissionUpdateAsync(
                userReplace with { Permissions = [.. userReplace.Permissions, new() { PermissionKey = unlisted, Granted = true }] }, cancellation));
            await Denied(HttpStatusCode.BadRequest, "PermissionNotListed", () => rootApi.AdminRolePermissionUpdateAsync(
                roleReplace with { PermissionKeys = [.. roleReplace.PermissionKeys, unlisted] }, cancellation));
        }
        var unchangedDirect = await api.AdminUserPermissionListAsync(user, cancellation);
        Assert.Equal(direct.Version, unchangedDirect.Version);
        Assert.Equal(direct.Permissions, unchangedDirect.Permissions);
        var unchangedRole = await api.AdminRolePermissionListAsync(role, cancellation);
        Assert.Equal(grants.Version, unchangedRole.Version);
        Assert.Equal(grants.PermissionKeys, unchangedRole.PermissionKeys);
        Assert.Equal(beforeAudit, await AuditCount());

        Assert.NotEqual(direct.Version, (await rootApi.AdminUserPermissionUpdateAsync(userRemove, cancellation)).Version);
        Assert.NotEqual(grants.Version, (await rootApi.AdminRolePermissionUpdateAsync(roleRemove, cancellation)).Version);
        Assert.DoesNotContain((await api.AdminUserPermissionListAsync(user, cancellation)).Permissions,
            entry => entry.PermissionKey == retired);
        Assert.Equal([warehouseRead], (await api.AdminRolePermissionListAsync(role, cancellation)).PermissionKeys);
        Assert.Equal(beforeAudit + 2, await AuditCount());

        async Task<int> AuditCount()
        {
            using var query = sql.CreateCommand();
            query.CommandText = "SELECT COUNT(*) FROM dbo.AdministrationAudit;";
            return (int)(await query.ExecuteScalarAsync(cancellation))!;
        }
    }

    private async Task<ApiTransport> SignIn(FixtureUser user)
    {
        using var browser = fixture.CreateClient();
        var auth = AuthorizationRequest.Create(scope: "administration.read administration.write");
        using var exchange = await ExchangeCode(browser, await GrantCode(browser, user, auth), auth.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var tokens = await ReadJson(exchange);
        var bearer = tokens.RootElement.GetProperty("access_token").GetString()!;
        return new(fixture.CreateClient(), _ => ValueTask.FromResult(bearer));
    }

    private static IEnumerable<AdminPermissionTreeNode> Flatten(IEnumerable<AdminPermissionTreeNode> nodes) =>
        nodes.SelectMany(node => Flatten(node.Children).Prepend(node));

    private static async Task Denied(HttpStatusCode status, string code, Func<Task> operation)
    {
        var error = await Assert.ThrowsAsync<ApiError>(operation);
        Assert.Equal(status, error.Status);
        Assert.Equal(code, error.ServiceError?.Code);
    }
}
