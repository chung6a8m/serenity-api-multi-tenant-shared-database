using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Serenity.Abstractions;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationPermissionTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RoleGrantDirectDenyAndInheritAreVisibleWithTheSameBearer()
    {
        var actor = await CreateUser(fixture, "permission-actor", allowRead: true);
        var target = await CreateUser(fixture, "permission-target", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using (var grant = sql.CreateCommand())
        {
            grant.CommandText = """
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
                    VALUES (@id, 'Administration:Security', 1), (@id, 'Warehouse:Create', 1);
                """;
            grant.Parameters.AddWithValue("@id", actor.Id);
            await grant.ExecuteNonQueryAsync(Cancellation);
        }

        using var api = await SignIn(actor, "administration.read administration.write");
        using var targetApi = await SignIn(target, "warehouse.read");
        await AssertRead(false);

        using var create = await Post(api, "Administration/Role/Create", new { RoleName = "Permission role" });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        using var role = await ReadJson(create);
        var roleId = role.RootElement.GetProperty("RoleId").GetInt32();
        var roleVersion = role.RootElement.GetProperty("Version").GetGuid();
        using var assign = await Post(api, "Administration/RolePermission/Update", new
        {
            RoleId = roleId, Version = roleVersion, PermissionKeys = new[] { "Warehouse:Read" }
        });
        Assert.Equal(HttpStatusCode.OK, assign.StatusCode);

        var version = await UserVersion();
        using var membership = await Post(api, "Administration/UserRole/Update",
            new { UserId = target.Id, Version = version, RoleIds = new[] { roleId } });
        Assert.Equal(HttpStatusCode.OK, membership.StatusCode);
        await AssertRead(true);

        using var denied = await Post(api, "Administration/UserPermission/Update", new
        {
            UserId = target.Id, Version = await UserVersion(),
            Permissions = new[] { new { PermissionKey = "Warehouse:Read", Granted = false } }
        });
        Assert.Equal(HttpStatusCode.OK, denied.StatusCode);
        await AssertRead(false);
        using var cleared = await Post(api, "Administration/UserPermission/Update", new
        {
            UserId = target.Id, Version = await UserVersion(), Permissions = Array.Empty<object>()
        });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        await AssertRead(true);
        using var effective = await Post(api, "Administration/UserPermission/Effective", new { UserId = target.Id });
        Assert.Equal(HttpStatusCode.OK, effective.StatusCode);
        using var evaluated = await ReadJson(effective);
        Assert.Contains(evaluated.RootElement.GetProperty("Permissions").EnumerateArray(),
            permission => permission.GetString() == "Warehouse:Read");

        using var roleChanged = await ReadJson(assign);
        using var removeRoleGrant = await Post(api, "Administration/RolePermission/Update", new
        {
            RoleId = roleId, Version = roleChanged.RootElement.GetProperty("Version").GetGuid(),
            PermissionKeys = Array.Empty<string>()
        });
        Assert.Equal(HttpStatusCode.OK, removeRoleGrant.StatusCode);
        await AssertRead(false);

        fixture.Host.Services.GetRequiredService<ITwoLevelCache>().Memory.Set("ImplicitPermissions",
            (IDictionary<string, HashSet<string>>)new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Warehouse:Create"] = new(StringComparer.OrdinalIgnoreCase) { "Warehouse:Read", "Warehouse:Update" },
                ["Warehouse:Update"] = new(StringComparer.OrdinalIgnoreCase) { "Warehouse:Delete" }
            });
        using var implied = await Post(api, "Administration/UserPermission/Update", new
        {
            UserId = target.Id, Version = await UserVersion(), Permissions = new[]
            {
                new { PermissionKey = "Warehouse:Read", Granted = false },
                new { PermissionKey = "Warehouse:Create", Granted = true }
            }
        });
        Assert.Equal(HttpStatusCode.OK, implied.StatusCode);
        await AssertRead(true);
        using var oneLevel = await Post(api, "Administration/UserPermission/Effective", new { UserId = target.Id });
        using var result = await ReadJson(oneLevel);
        var publicKeys = result.RootElement.GetProperty("Permissions").EnumerateArray().Select(key => key.GetString()).ToArray();
        Assert.Contains("Warehouse:Read", publicKeys);
        Assert.Contains("Warehouse:Update", publicKeys);
        Assert.DoesNotContain("Warehouse:Delete", publicKeys);

        var concurrent = await Task.WhenAll(
            Post(api, "Administration/UserPermission/Effective", new { UserId = target.Id }),
            Post(api, "Administration/UserPermission/Effective", new { UserId = actor.Id }),
            Post(api, "Administration/UserPermission/Effective", new { UserId = target.Id }));
        try
        {
            using var first = await ReadJson(concurrent[0]);
            using var actorResult = await ReadJson(concurrent[1]);
            using var again = await ReadJson(concurrent[2]);
            Assert.Equal(first.RootElement.GetRawText(), again.RootElement.GetRawText());
            Assert.Contains(actorResult.RootElement.GetProperty("Permissions").EnumerateArray(),
                key => key.GetString() == "Administration:Security");
            Assert.DoesNotContain(first.RootElement.GetProperty("Permissions").EnumerateArray(),
                key => key.GetString() == "Administration:Security");
        }
        finally
        {
            foreach (var response in concurrent)
                response.Dispose();
        }
        using (var deactivate = sql.CreateCommand())
        {
            deactivate.CommandText = "UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @id;";
            deactivate.Parameters.AddWithValue("@id", target.Id);
            await deactivate.ExecuteNonQueryAsync(Cancellation);
        }
        using var inactive = await Post(api, "Administration/UserPermission/Effective", new { UserId = target.Id });
        using var noPermissions = await ReadJson(inactive);
        Assert.False(noPermissions.RootElement.GetProperty("IsActive").GetBoolean());
        Assert.Empty(noPermissions.RootElement.GetProperty("Permissions").EnumerateArray());

        async Task<Guid> UserVersion()
        {
            using var response = await Post(api, "Administration/User/Retrieve", new { UserId = target.Id });
            using var body = await ReadJson(response);
            return body.RootElement.GetProperty("Entity").GetProperty("Version").GetGuid();
        }

        async Task AssertRead(bool allowed)
        {
            using var response = await targetApi.GetAsync("/api/v1/me", Cancellation);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var me = await ReadJson(response);
            Assert.Equal(allowed, me.RootElement.GetProperty("Operations").EnumerateArray()
                .Any(operation => operation.GetString() == "WarehouseList"));
            using var warehouse = await Post(targetApi, "Warehouse/List", new { });
            Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden, warehouse.StatusCode);
        }
    }

    [Fact]
    public async Task StaleKeyRemovalAndFailedReplacementPreserveOwnerVersionAndGrantSet()
    {
        var actor = await CreateUser(fixture, "permission-rollback-actor", allowRead: true);
        var target = await CreateUser(fixture, "permission-rollback-target", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        await Execute("""
            INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES
                (@actor, 'Administration:Security', 1), (@actor, 'legacy:retired', 1),
                (@target, 'legacy:retired', 1);
            """);
        using var api = await SignIn(actor, "administration.read administration.write");
        using var initial = await Post(api, "Administration/UserPermission/List", new { UserId = target.Id });
        using var original = await ReadJson(initial);
        var version = original.RootElement.GetProperty("Version").GetGuid();

        var change = new
        {
            UserId = target.Id, Version = version,
            Permissions = new[] { new { PermissionKey = "Warehouse:Read", Granted = true } }
        };
        await Execute("""
            CREATE TRIGGER dbo.FixturePermissionInsertFailure ON dbo.UserPermissions AFTER INSERT AS
                THROW 51031, 'Synthetic permission fixture', 1;
            """);
        try
        {
            using var failed = await Post(api, "Administration/UserPermission/Update", change);
            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            using var unchanged = await Post(api, "Administration/UserPermission/List", new { UserId = target.Id });
            using var rolledBack = await ReadJson(unchanged);
            Assert.Equal(original.RootElement.GetRawText(), rolledBack.RootElement.GetRawText());
        }
        finally
        {
            await Execute("DROP TRIGGER dbo.FixturePermissionInsertFailure;");
        }

        using var success = await Post(api, "Administration/UserPermission/Update", change);
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        using var response = await ReadJson(success);
        var next = response.RootElement.GetProperty("Version").GetGuid();
        using var addRetired = await Post(api, "Administration/UserPermission/Update", new
        {
            UserId = target.Id, Version = next,
            Permissions = new[] { new { PermissionKey = "legacy:retired", Granted = true } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, addRetired.StatusCode);
        using var error = await ReadJson(addRetired);
        Assert.Equal("PermissionNotListed", error.RootElement.GetProperty("Error").GetProperty("Code").GetString());
        using var missingBoolean = await Post(api, "Administration/UserPermission/Update", new
        {
            UserId = target.Id, Version = next, Permissions = new[] { new { PermissionKey = "Warehouse:Read" } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingBoolean.StatusCode);
        using var duplicate = await Post(api, "Administration/UserPermission/Update", new
        {
            UserId = target.Id, Version = next, Permissions = new[]
            {
                new { PermissionKey = "Warehouse:Read", Granted = true },
                new { PermissionKey = "warehouse:read", Granted = false }
            }
        });
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);

        var changes = await Task.WhenAll(
            Post(api, "Administration/UserPermission/Update", new
            {
                UserId = target.Id, Version = next, Permissions = Array.Empty<object>()
            }),
            Post(api, "Administration/UserPermission/Update", new
            {
                UserId = target.Id, Version = next, Permissions = new[] { new { PermissionKey = "Warehouse:Read", Granted = false } }
            }));
        try
        {
            Assert.Single(changes, changeResult => changeResult.StatusCode == HttpStatusCode.OK);
            Assert.Single(changes, changeResult => changeResult.StatusCode == HttpStatusCode.Conflict);
        }
        finally
        {
            foreach (var changeResult in changes)
                changeResult.Dispose();
        }

        async Task Execute(string statement)
        {
            using var command = sql.CreateCommand();
            command.CommandText = statement;
            if (statement.Contains("@actor", StringComparison.Ordinal))
            {
                command.Parameters.AddWithValue("@actor", actor.Id);
                command.Parameters.AddWithValue("@target", target.Id);
            }
            await command.ExecuteNonQueryAsync(Cancellation);
        }
    }

    private async Task<HttpClient> SignIn(FixtureUser user, string scope)
    {
        using var browser = fixture.CreateClient();
        var request = AuthorizationRequest.Create(scope: scope);
        var code = await GrantCode(browser, user, request);
        using var exchange = await ExchangeCode(browser, code, request.Verifier);
        using var result = await ReadJson(exchange);
        var api = fixture.CreateClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            result.RootElement.GetProperty("access_token").GetString());
        return api;
    }

    private static async Task<HttpResponseMessage> Post(HttpClient api, string path, object body)
    {
        using var content = JsonContent.Create(body, options: JsonSerializerOptions.Default);
        return await api.PostAsync("/api/v1/" + path, content, Cancellation);
    }
}
