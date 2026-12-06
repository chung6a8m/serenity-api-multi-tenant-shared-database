using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    internal const string RoleReferencePath = "/api/v1/Administration/Role/Reference";

    [Fact]
    public async Task AdminRoleReferenceChecksCurrentAuthorityAndValidatesBeforeReadingTheCatalog()
    {
        using var browserA = fixture.CreateClient();
        using var browserB = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var first = await CreateUser("role-reference-a", allowRead: true);
        var second = await CreateUser("role-reference-b", allowRead: false);
        await using var sql = await OpenSql();
        foreach (var id in new[] { first.Id, second.Id })
            await ChangePermission(sql,
                "INSERT INTO dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@user, 'Administration:Security', 1);",
                id, roleId: 0);
        var tokenA = await GrantRoleLookupToken(browserA, first);
        var tokenB = await GrantRoleLookupToken(browserB, second);
        using var warehouse = fixture.CreateClient();
        var warehouseToken = await GrantAccessToken(warehouse, first);
        using var commands = new LookupCommandObserver(fixture.DatabaseName, "SELECT TOP (501)");
        using var authorityQueries = new LookupCommandObserver(fixture.DatabaseName, "TokenFamilies");

        using var anonymous = await SendWarehouseRead(api, RoleReferencePath, "{}");
        await AssertBearerChallenge(anonymous);
        using var cookieOnly = await SendWarehouseRead(browserA, RoleReferencePath, "{}");
        await AssertBearerChallenge(cookieOnly);
        using var noScope = await SendWarehouseRead(api, RoleReferencePath, "{}", warehouseToken);
        await AssertBoundaryError(noScope, HttpStatusCode.Forbidden, "AccessDenied");

        foreach (var body in new[]
        {
            """{"KnownRevision":3}""", """{"KnownRevision":"x y"}""", """{"KnownRevision":"\u007f"}""",
            """{"KnownRevision":"Điều"}""", """{"KnownRevision":"\n"}""", """{"Search":null}""",
            """{"KnownRevision":""", JsonSerializer.Serialize(new { KnownRevision = new string('a', 129) })
        })
        {
            using var invalid = await SendWarehouseRead(api, RoleReferencePath, body, tokenA);
            await AssertBoundaryError(invalid, HttpStatusCode.BadRequest, "InvalidRequest");
        }
        using var oversized = await SendWarehouseRead(api, RoleReferencePath, "{}" + new string(' ', 65535), tokenA);
        await AssertBoundaryError(oversized, HttpStatusCode.RequestEntityTooLarge, "RequestTooLarge");
        using var get = await api.GetAsync(RoleReferencePath, Cancellation);
        await AssertBoundaryError(get, HttpStatusCode.MethodNotAllowed, "MethodNotAllowed");
        using var unsupported = new HttpRequestMessage(HttpMethod.Post, RoleReferencePath)
        {
            Content = new StringContent("{}", Encoding.UTF8, "text/plain")
        };
        unsupported.Headers.Authorization = new("Bearer", tokenA);
        using var media = await api.SendAsync(unsupported, Cancellation);
        await AssertBoundaryError(media, HttpStatusCode.UnsupportedMediaType, "UnsupportedMediaType");
        Assert.Equal(0, commands.Count);

        var cold = await Snapshot(api, "{}", tokenA, unchanged: false);
        Assert.Equal(1, commands.Count);
        Assert.Equal(5, commands.LastTimeout);
        var authorityAfterCold = authorityQueries.Count;
        var known = JsonSerializer.Serialize(new { KnownRevision = cold.GetProperty("Revision").GetString() });
        var secondView = await Snapshot(api, """{"KnownRevision":"v9.opaque"}""", tokenB, unchanged: false);
        Assert.Equal(cold.GetRawText(), secondView.GetRawText());
        await Snapshot(browserB, known, tokenA, unchanged: true);
        Assert.True(authorityQueries.Count > authorityAfterCold);
        Assert.Equal(1, commands.Count);

        await ChangePermission(sql,
            "DELETE dbo.UserPermissions WHERE UserId = @user AND PermissionKey = 'Administration:Security';",
            second.Id, roleId: 0);
        using var forbidden = await SendWarehouseRead(browserA, RoleReferencePath, known, tokenB);
        await AssertBoundaryError(forbidden, HttpStatusCode.Forbidden, "AccessDenied");
        using var me = await GetMe(api, tokenB);
        using var profile = await ReadJson(me);
        Assert.DoesNotContain(profile.RootElement.GetProperty("Operations").EnumerateArray(),
            operation => operation.GetString() == "AdminRoleReference");
        using var revoke = await SendWarehouseRead(api, "/api/v1/sessions/revoke-all", "{}", tokenB);
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        using var revoked = await SendWarehouseRead(api, RoleReferencePath, known, tokenB);
        await AssertBearerChallenge(revoked);
        await Snapshot(api, known, tokenA, unchanged: true);
        await Snapshot(api, """{"KnownRevision":null}""", tokenA, unchanged: false);
        await Snapshot(api, """{"KnownRevision":""}""", tokenA, unchanged: false);
        await ChangePermission(sql, "UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @user;", first.Id, roleId: 0);
        using var disabled = await SendWarehouseRead(api, RoleReferencePath, known, tokenA);
        await AssertBearerChallenge(disabled);
        Assert.Equal(1, commands.Count);

        async Task<JsonElement> Snapshot(HttpClient client, string body, string token, bool unchanged)
        {
            using var response = await SendWarehouseRead(client, RoleReferencePath, body, token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Null(response.Headers.ETag);
            using var json = await ReadJson(response);
            var payload = json.RootElement;
            Assert.Equal(new[] { "Revision", "Unchanged", "Entities" }, payload.EnumerateObject().Select(x => x.Name));
            Assert.Matches("^v1\\.[0-9a-f]{64}$", payload.GetProperty("Revision").GetString()!);
            Assert.Equal(unchanged, payload.GetProperty("Unchanged").GetBoolean());
            var rows = payload.GetProperty("Entities").EnumerateArray();
            if (unchanged)
                Assert.Empty(rows);
            else
                Assert.All(rows, row => Assert.Equal(new[] { "RoleId", "RoleName" },
                    row.EnumerateObject().Select(x => x.Name)));
            return payload.Clone();
        }
    }
}
