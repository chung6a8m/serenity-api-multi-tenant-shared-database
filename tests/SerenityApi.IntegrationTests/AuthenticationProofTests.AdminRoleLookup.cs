using System.Net;
using System.Text.Json;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    internal const string AdminRoleLookup = "/api/v1/Administration/Role/Lookup";

    [Fact]
    public async Task AdminRoleLookupUsesCurrentBearerScopePermissionAndSession()
    {
        using var adminBrowser = fixture.CreateClient();
        using var deniedBrowser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var admin = await CreateUser("role-lookup-admin", allowRead: true);
        var denied = await CreateUser("role-lookup-denied", allowRead: false);
        await using var sql = await OpenSql();
        await ChangePermission(sql,
            "INSERT INTO dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@user, 'Administration:Security', 1);",
            admin.Id, roleId: 0);
        var adminToken = await GrantRoleLookupToken(adminBrowser, admin);
        var deniedToken = await GrantRoleLookupToken(deniedBrowser, denied);
        using var warehouseBrowser = fixture.CreateClient();
        var warehouseToken = await GrantAccessToken(warehouseBrowser, admin);
        using var commands = new LookupCommandObserver(fixture.DatabaseName, "dbo.Roles r WHERE");

        using var anonymous = await SendWarehouseRead(api, AdminRoleLookup, "{}");
        await AssertBearerChallenge(anonymous);
        using var cookieOnly = await SendWarehouseRead(adminBrowser, AdminRoleLookup, "{}");
        await AssertBearerChallenge(cookieOnly);
        using var invalidBearer = await SendWarehouseRead(adminBrowser, AdminRoleLookup, "{}", "invalid");
        await AssertBearerChallenge(invalidBearer);
        using var warehouseOnly = await SendWarehouseRead(api, AdminRoleLookup, "{}", warehouseToken);
        await AssertBoundaryError(warehouseOnly, HttpStatusCode.Forbidden, "AccessDenied");
        using var warehouseWithoutScope = await SendWarehouseRead(api, WarehouseLookup, "{}", adminToken);
        await AssertBoundaryError(warehouseWithoutScope, HttpStatusCode.Forbidden, "AccessDenied");
        Assert.Equal(0, commands.Count);

        using var warmAdmin = await SendWarehouseRead(api, AdminRoleLookup, "{}", adminToken);
        Assert.Equal(HttpStatusCode.OK, warmAdmin.StatusCode);
        var afterWarm = commands.Count;
        Assert.Equal(1, afterWarm);
        using var rejected = await SendWarehouseRead(adminBrowser, AdminRoleLookup, "{}", deniedToken);
        await AssertBoundaryError(rejected, HttpStatusCode.Forbidden, "AccessDenied");
        Assert.Equal(afterWarm, commands.Count);
        using var warmAgain = await SendWarehouseRead(deniedBrowser, AdminRoleLookup, "{}", adminToken);
        Assert.Equal(HttpStatusCode.OK, warmAgain.StatusCode);

        await ChangePermission(sql,
            "DELETE dbo.UserPermissions WHERE UserId = @user AND PermissionKey = 'Administration:Security';",
            admin.Id, roleId: 0);
        using var deniedAfterCommit = await SendWarehouseRead(api, AdminRoleLookup, "{}", adminToken);
        await AssertBoundaryError(deniedAfterCommit, HttpStatusCode.Forbidden, "AccessDenied");
        using var me = await GetMe(api, adminToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        using var profile = await ReadJson(me);
        Assert.DoesNotContain(profile.RootElement.GetProperty("Operations").EnumerateArray(),
            operation => operation.GetString() == "AdminRoleLookup");
        Assert.Equal(afterWarm + 1, commands.Count);

        using var revocation = await SendWarehouseRead(api, "/api/v1/sessions/revoke-all", "{}", adminToken);
        Assert.Equal(HttpStatusCode.OK, revocation.StatusCode);
        using var revoked = await SendWarehouseRead(api, AdminRoleLookup, "{}", adminToken);
        await AssertBearerChallenge(revoked);
        Assert.Equal(afterWarm + 1, commands.Count);
    }

    [Fact]
    public async Task AdminRoleLookupPaginatesAnAllowlistedProjectionAndBoundsSqlCommands()
    {
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var user = await CreateUser("role-lookup-paging", allowRead: false);
        await using var sql = await OpenSql();
        await ChangePermission(sql,
            "INSERT INTO dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@user, 'Administration:Security', 1);",
            user.Id, roleId: 0);
        var token = await GrantRoleLookupToken(browser, user);
        var prefix = "Lookup Điều " + Guid.NewGuid().ToString("N");
        using var seed = sql.CreateCommand();
        seed.CommandText = """
            INSERT dbo.Roles (RoleName) VALUES (@prefix + N' C'), (@prefix + N' A'), (@prefix + N' B');
            SELECT RoleId FROM dbo.Roles WHERE CHARINDEX(@prefix, RoleName) = 1 ORDER BY RoleName, RoleId;
            """;
        seed.Parameters.AddWithValue("@prefix", prefix);
        var ids = new List<int>();
        await using (var rows = await seed.ExecuteReaderAsync(Cancellation))
            while (await rows.ReadAsync(Cancellation))
                ids.Add(rows.GetInt32(0));
        Assert.Equal(3, ids.Count);
        try
        {
            using var commands = new LookupCommandObserver(fixture.DatabaseName, "dbo.Roles r WHERE");
            await AssertPage(JsonSerializer.Serialize(new { Search = " " + prefix + " ", Take = 2 }), 0, 2, true, [0, 1]);
            Assert.Equal(1, commands.Count);
            Assert.Equal(5, commands.LastTimeout);
            await AssertPage(JsonSerializer.Serialize(new { Search = prefix, Skip = 2, Take = 2 }), 2, 2, false, [2]);
            await AssertPage(JsonSerializer.Serialize(new { Search = prefix, Skip = int.MaxValue - 201, Take = 2 }),
                int.MaxValue - 201, 2, false, []);
            await AssertPage(JsonSerializer.Serialize(new { Search = prefix, Take = 0 }), 0, 50, false, [0, 1, 2]);
            await AssertPage(JsonSerializer.Serialize(new { Search = prefix, Take = 501 }), 0, 200, false, [0, 1, 2]);
            await AssertPage(JsonSerializer.Serialize(new { Search = prefix + " absent", Take = (int?)null }), 0, 50, false, []);
            await AssertPage(JsonSerializer.Serialize(new { Search = new string('x', 100) }), 0, 50, false, []);

            // Start with a nonmatching letter because SQL collation can ignore emoji.
            var unicodeSearch = "x" + string.Concat(Enumerable.Repeat("😀", 99));
            await AssertPage(JsonSerializer.Serialize(new { Search = unicodeSearch }), 0, 50, false, []);

            var validCommandCount = commands.Count;
            foreach (var body in new[]
            {
                """{"Skip":2147483647}""", """{"Skip":-1}""", """{"Take":-1}""", """{"Sort":["RoleId"]}""",
                """{"IncludeColumns":["Version"]}""", """{"Criteria":[]}""", """{"Skip":""",
                JsonSerializer.Serialize(new { Search = new string('x', 101) }),
                JsonSerializer.Serialize(new { Search = unicodeSearch + "😀" })
            })
            {
                using var response = await SendWarehouseRead(api, AdminRoleLookup, body, token);
                await AssertBoundaryError(response, HttpStatusCode.BadRequest, "InvalidRequest");
            }
            using var oversized = await SendWarehouseRead(api, AdminRoleLookup, "{}" + new string(' ', 65535), token);
            await AssertBoundaryError(oversized, HttpStatusCode.RequestEntityTooLarge, "RequestTooLarge");
            Assert.Equal(validCommandCount, commands.Count);

            using var legacy = await SendWarehouseRead(api, "/api/v1/Administration/Role/List",
                JsonSerializer.Serialize(new { Search = prefix }), token);
            Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
            using var legacyBody = await ReadJson(legacy);
            Assert.Equal(3, legacyBody.RootElement.GetProperty("TotalCount").GetInt32());
            Assert.Equal(validCommandCount + 2, commands.Count);
            Assert.Equal(30, commands.LastTimeout);
            using var legacyUnicode = await SendWarehouseRead(api, "/api/v1/Administration/Role/List",
                JsonSerializer.Serialize(new { Search = unicodeSearch }), token);
            await AssertBoundaryError(legacyUnicode, HttpStatusCode.BadRequest, "InvalidRequest");
            Assert.Equal(validCommandCount + 2, commands.Count);
            using var legacyZero = await SendWarehouseRead(api, "/api/v1/Administration/Role/List", """{"Take":0}""", token);
            await AssertBoundaryError(legacyZero, HttpStatusCode.BadRequest, "InvalidRequest");
        }
        finally
        {
            using var cleanup = sql.CreateCommand();
            cleanup.CommandText = "DELETE FROM dbo.Roles WHERE CHARINDEX(@prefix, RoleName) = 1;";
            cleanup.Parameters.AddWithValue("@prefix", prefix);
            await cleanup.ExecuteNonQueryAsync(CancellationToken.None);
        }

        async Task AssertPage(string body, int skip, int take, bool more, int[] indexes)
        {
            using var response = await SendWarehouseRead(api, AdminRoleLookup, body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Null(response.Headers.Age);
            using var json = await ReadJson(response);
            var page = json.RootElement;
            Assert.Equal(new[] { "Entities", "Skip", "Take", "More" },
                page.EnumerateObject().Select(property => property.Name));
            Assert.Equal(skip, page.GetProperty("Skip").GetInt32());
            Assert.Equal(take, page.GetProperty("Take").GetInt32());
            Assert.Equal(more, page.GetProperty("More").GetBoolean());
            Assert.Equal(indexes.Select(index => (ids[index], prefix + " " + "ABC"[index])),
                page.GetProperty("Entities").EnumerateArray().Select(row =>
                {
                    Assert.Equal(new[] { "RoleId", "RoleName" }, row.EnumerateObject().Select(property => property.Name));
                    return (row.GetProperty("RoleId").GetInt32(), Assert.IsType<string>(row.GetProperty("RoleName").GetString()));
                }));
        }
    }

    private static async Task<string> GrantRoleLookupToken(HttpClient browser, FixtureUser user)
    {
        var authorization = AuthorizationRequest.Create(scope: "administration.read");
        var code = await GrantCode(browser, user, authorization);
        using var exchange = await ExchangeCode(browser, code, authorization.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        return await ReadAccessToken(exchange);
    }
}
