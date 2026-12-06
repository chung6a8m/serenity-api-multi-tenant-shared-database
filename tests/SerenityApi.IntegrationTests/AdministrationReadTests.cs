using Microsoft.Data.SqlClient;
using SerenityApi.Sdk;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationReadTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AdminOnlyScopesGetApiAudienceAndAdminReadNeverExposesCredentialFields()
    {
        var user = await CreateUser(fixture, "administration-reader", allowRead: true);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
                VALUES (@id, 'Administration:Security', 1);
                """;
            command.Parameters.AddWithValue("@id", user.Id);
            await command.ExecuteNonQueryAsync(Cancellation);
        }

        using var browser = fixture.CreateClient();
        var authorization = AuthorizationRequest.Create(scope: "administration.read");
        var code = await GrantCode(browser, user, authorization);
        using var exchange = await ExchangeCode(browser, code, authorization.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var tokens = await ReadJson(exchange);
        var token = tokens.RootElement.GetProperty("access_token").GetString();
        using var api = fixture.CreateClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var me = await api.GetAsync("/api/v1/me", Cancellation);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        using var profile = await ReadJson(me);
        Assert.Contains(profile.RootElement.GetProperty("Operations").EnumerateArray(),
            item => item.GetString() == "AdminUserRetrieve");
        Assert.DoesNotContain(profile.RootElement.GetProperty("Operations").EnumerateArray(),
            item => item.GetString() == "WarehouseList");

        using var response = await Post(api, "Administration/User/Retrieve", $$"""{"UserId":{{user.Id}}}""");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var lookup = await ReadJson(response);
        var entity = lookup.RootElement.GetProperty("Entity");
        Assert.Equal(new[] { "DisplayName", "Email", "IsActive", "UserId", "Username", "Version" },
            entity.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.NotEqual(Guid.Empty, entity.GetProperty("Version").GetGuid());

        using var unauthorized = await Post(api, "Warehouse/List", "{}");
        Assert.Equal(HttpStatusCode.Forbidden, unauthorized.StatusCode);
        using var forbiddenFilter = await Post(api, "Administration/User/List", """{"Sort":["PasswordHash"]}""");
        Assert.Equal(HttpStatusCode.BadRequest, forbiddenFilter.StatusCode);
        using var forbiddenField = await Post(api, "Administration/User/List", """{"IncludeColumns":["PasswordHash"]}""");
        Assert.Equal(HttpStatusCode.BadRequest, forbiddenField.StatusCode);
    }

    [Fact]
    public async Task CompleteAssociationSetsKeepTheirOwnerVersionAndRejectOversizedData()
    {
        var operatorUser = await CreateUser(fixture, "administration-associations", allowRead: false);
        var target = await CreateUser(fixture, "association-target", allowRead: false);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using (var seed = connection.CreateCommand())
        {
            seed.CommandText = """
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
                    VALUES (@operator, 'Administration:Security', 1);
                INSERT dbo.Roles (RoleName) VALUES ('Synthetic association role');
                DECLARE @roleId int = SCOPE_IDENTITY();
                INSERT dbo.UserRoles (UserId, RoleId) VALUES (@target, @roleId);
                INSERT dbo.RolePermissions (RoleId, PermissionKey) VALUES (@roleId, 'Warehouse:Read');
                ;WITH numbers AS (
                    SELECT TOP (1001) ROW_NUMBER() OVER (ORDER BY a.object_id, b.object_id) n
                    FROM sys.all_objects a CROSS JOIN sys.all_objects b
                )
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
                    SELECT @target, CONCAT(N'Synthetic:', n, REPLICATE(N'界', 78)), n % 2 FROM numbers;
                """;
            seed.Parameters.AddWithValue("@operator", operatorUser.Id);
            seed.Parameters.AddWithValue("@target", target.Id);
            await seed.ExecuteNonQueryAsync(Cancellation);
        }

        using var browser = fixture.CreateClient();
        var auth = AuthorizationRequest.Create(scope: "administration.read");
        var code = await GrantCode(browser, operatorUser, auth);
        using var exchange = await ExchangeCode(browser, code, auth.Verifier);
        using var token = await ReadJson(exchange);
        using var transport = new ApiTransport(fixture.CreateClient(),
            _ => ValueTask.FromResult(token.RootElement.GetProperty("access_token").GetString()!));
        var api = new ApiClient(transport);
        var request = new AdminUserIdRequest { UserId = target.Id };
        var tooMany = await Assert.ThrowsAsync<ApiError>(() => api.AdminUserPermissionListAsync(request, Cancellation));
        Assert.Equal(HttpStatusCode.Conflict, tooMany.Status);
        Assert.Equal("AssociationSetTooLarge", tooMany.ServiceError?.Code);

        using (var trim = connection.CreateCommand())
        {
            trim.CommandText = "DELETE TOP (1) dbo.UserPermissions WHERE UserId = @target;";
            trim.Parameters.AddWithValue("@target", target.Id);
            Assert.Equal(1, await trim.ExecuteNonQueryAsync(Cancellation));
        }
        var user = await api.AdminUserRetrieveAsync(request, Cancellation);
        var stored = await api.AdminUserPermissionListAsync(request, Cancellation);
        Assert.Equal(1000, stored.Permissions.Length);
        Assert.Equal(user.Entity.Version, stored.Version);
        Assert.All(stored.Permissions, item => Assert.Contains('界', item.PermissionKey));
        var roles = await api.AdminUserRoleListAsync(request, Cancellation);
        Assert.Equal(stored.Version, roles.Version);
        var roleId = Assert.Single(roles.RoleIds);
        var role = await api.AdminRoleRetrieveAsync(new AdminRoleIdRequest { RoleId = roleId }, Cancellation);
        var rolePermissions = await api.AdminRolePermissionListAsync(new AdminRoleIdRequest { RoleId = roleId }, Cancellation);
        Assert.Equal(role.Entity.Version, rolePermissions.Version);
        Assert.Equal(new[] { "Warehouse:Read" }, rolePermissions.PermissionKeys);
        var derived = await api.AdminUserPermissionListRolePermissionsAsync(request, Cancellation);
        Assert.Equal(stored.Version, derived.Version);
        Assert.Equal(rolePermissions.PermissionKeys, derived.PermissionKeys);
        var catalog = await api.AdminPermissionListAsync(new AdminPermissionListRequest { Search = "Administration:" }, Cancellation);
        Assert.Contains(catalog.Entities, item => item.PermissionKey == "Administration:Credentials" && !item.CanGrant);
    }

    private static async Task<HttpResponseMessage> Post(HttpClient api, string path, string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        return await api.PostAsync("/api/v1/" + path, content, Cancellation);
    }
}
