using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Serenity.Abstractions;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationPermissionTreeTests(AdministrationTwoRootsFixture fixture)
    : IClassFixture<AdministrationTwoRootsFixture>
{
    private const string TreeRoute = "/api/v1/Administration/Permission/Tree";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TreeMatchesTheEntireFlatCatalogAndReevaluatesGrantabilityForEachBearer()
    {
        var a = await CreateUser(fixture, "tree-actor-a", allowRead: true);
        var b = await CreateUser(fixture, "tree-actor-b", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using (var seed = sql.CreateCommand())
        {
            seed.CommandText = """
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
                    VALUES (@a, 'Administration:Security', 1), (@b, 'Administration:Security', 1);
                """;
            seed.Parameters.AddWithValue("@a", a.Id);
            seed.Parameters.AddWithValue("@b", b.Id);
            await seed.ExecuteNonQueryAsync(Cancellation);
        }

        using var browserA = fixture.CreateClient();
        using var browserB = fixture.CreateClient();
        var tokenA = await SignIn(browserA, a, "administration.read");
        var tokenB = await SignIn(browserB, b, "administration.read");
        using var apiA = BearerClient(tokenA);
        using var apiB = BearerClient(tokenB);
        var first = await ReadTree(apiA);
        var second = await ReadTree(apiB);
        Assert.Equal(first.Keys, second.Keys);
        Assert.True(first["Warehouse:Read"].CanGrant);
        Assert.False(second["Warehouse:Read"].CanGrant);
        Assert.Equal(first.ToArray(), (await ReadTree(apiA)).ToArray());
        foreach (var key in new[] { "Warehouse:Create", "Warehouse:Delete", "Warehouse:Read", "Warehouse:Update",
            "Administration:Security", "Administration:Credentials" })
            Assert.Contains(key, first.Keys);

        using var scope = fixture.Host.Services.CreateScope();
        var registered = scope.ServiceProvider.GetRequiredService<IPermissionKeyLister>()
            .ListPermissionKeys(includeRoles: false).Where(key => !key.EndsWith(':')).Order(StringComparer.Ordinal);
        Assert.Equal(registered, first.Keys);
        foreach (var (api, tree) in new[] { (apiA, first), (apiB, second) })
        {
            var flat = new SortedDictionary<string, (string Title, string Implies, bool CanGrant)>(StringComparer.Ordinal);
            for (var skip = 0; ; skip += 2)
            {
                using var page = await Post(api, "/api/v1/Administration/Permission/List", $$"""{"Skip":{{skip}},"Take":2}""");
                Assert.Equal(HttpStatusCode.OK, page.StatusCode);
                using var data = await ReadJson(page);
                foreach (var entry in data.RootElement.GetProperty("Entities").EnumerateArray())
                {
                    var key = entry.GetProperty("PermissionKey").GetString()!;
                    if (!key.EndsWith(':'))
                        flat.Add(key, Metadata(entry));
                }
                if (!data.RootElement.GetProperty("More").GetBoolean())
                    break;
            }
            Assert.Equal(flat.ToArray(), tree.ToArray());
        }

        // A delegated administrator cannot manage another holder of Administration:Security.
        var root = await CreateUser(fixture, "RootFirst", allowRead: false, exactUsername: true);
        using var rootBrowser = fixture.CreateClient();
        using var rootApi = BearerClient(await SignIn(rootBrowser, root, "administration.read administration.write"));
        using var target = await Post(rootApi, "/api/v1/Administration/UserPermission/List", $$"""{"UserId":{{b.Id}}}""");
        Assert.Equal(HttpStatusCode.OK, target.StatusCode);
        using var associations = await ReadJson(target);
        var version = associations.RootElement.GetProperty("Version").GetGuid();
        using var change = await Post(rootApi, "/api/v1/Administration/UserPermission/Update", $$"""
            {"UserId":{{b.Id}},"Version":"{{version}}","Permissions":[
                {"PermissionKey":"Administration:Security","Granted":true},
                {"PermissionKey":"Warehouse:Read","Granted":true}]}
            """);
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        Assert.True((await ReadTree(apiB))["Warehouse:Read"].CanGrant);
        await AssertCapability(apiB, true);

        using var changed = await ReadJson(change);
        version = changed.RootElement.GetProperty("Version").GetGuid();
        using var remove = await Post(rootApi, "/api/v1/Administration/UserPermission/Update", $$"""
            {"UserId":{{b.Id}},"Version":"{{version}}","Permissions":[{"PermissionKey":"Warehouse:Read","Granted":true}]}
            """);
        Assert.Equal(HttpStatusCode.OK, remove.StatusCode);
        await AssertCapability(apiB, false);
        await AssertPost(apiB, "{}", HttpStatusCode.Forbidden, "AccessDenied");

        using var revoked = await Post(apiA, "/api/v1/sessions/revoke-all", "{}");
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        await AssertPost(apiA, "{}", HttpStatusCode.Unauthorized, "NotLoggedIn");
        using var revokedMe = await apiA.GetAsync("/api/v1/me", Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedMe.StatusCode);
    }

    [Fact]
    public async Task TreeUsesTheStrictAdministrationHttpBoundary()
    {
        var actor = await CreateUser(fixture, "tree-boundary", allowRead: true);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using (var seed = sql.CreateCommand())
        {
            seed.CommandText = "INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@id, 'Administration:Security', 1);";
            seed.Parameters.AddWithValue("@id", actor.Id);
            await seed.ExecuteNonQueryAsync(Cancellation);
        }

        var directory = Environment.GetEnvironmentVariable("SAPI_CAPABILITY_MATRIX_DIR");
        var receipts = new List<object>();
        using var anonymous = fixture.CreateClient();
        await VerifyPost("anonymous", anonymous, "{}", HttpStatusCode.Unauthorized, "NotLoggedIn");
        using var browser = fixture.CreateClient();
        var token = await SignIn(browser, actor, "administration.read");
        await VerifyPost("cookie only", browser, "{}", HttpStatusCode.Unauthorized, "NotLoggedIn");
        browser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "invalid-synthetic-token");
        await VerifyPost("cookie and invalid bearer", browser, "{}", HttpStatusCode.Unauthorized, "NotLoggedIn");
        browser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await VerifyPost("cookie and valid bearer", browser, "{}", HttpStatusCode.OK);
        using var api = BearerClient(token);
        await AssertCapability(api, true);
        foreach (var body in new[] { "", "null", "{", "[]", """{"Skip":0}""", """{"UserId":1}""" })
            await VerifyPost("invalid JSON body", api, body, HttpStatusCode.BadRequest, "InvalidRequest");
        await VerifyPost("media type", api, "{}", HttpStatusCode.UnsupportedMediaType, "UnsupportedMediaType", "text/plain");
        await VerifyPost("over byte limit", api, "{" + new string(' ', 65535) + "}", HttpStatusCode.RequestEntityTooLarge, "RequestTooLarge");
        await VerifyPost("at byte limit", api, "{" + new string(' ', 65534) + "}", HttpStatusCode.OK);
        using var wrongMethod = await api.GetAsync(TreeRoute, Cancellation);
        await AssertStatus(wrongMethod, HttpStatusCode.MethodNotAllowed, "MethodNotAllowed");
        Assert.Contains("POST", wrongMethod.Content.Headers.Allow);
        await Record("wrong method", "GET", null, null, wrongMethod);

        await using (var deactivate = sql.CreateCommand())
        {
            deactivate.CommandText = "UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @id;";
            deactivate.Parameters.AddWithValue("@id", actor.Id);
            await deactivate.ExecuteNonQueryAsync(Cancellation);
        }
        await VerifyPost("disabled account", api, "{}", HttpStatusCode.Unauthorized, "NotLoggedIn");
        using var me = await api.GetAsync("/api/v1/me", Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);

        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "permission-tree-http.json"),
                JsonSerializer.Serialize(receipts, new JsonSerializerOptions { WriteIndented = true }), Cancellation);
        }

        async Task VerifyPost(string scenario, HttpClient client, string body, HttpStatusCode status,
            string? error = null, string mediaType = "application/json")
        {
            using var response = await Post(client, TreeRoute, body, mediaType);
            await AssertStatus(response, status, error);
            await Record(scenario, "POST", body, mediaType, response);
        }

        async Task Record(string scenario, string method, string? body, string? mediaType, HttpResponseMessage response)
        {
            if (string.IsNullOrWhiteSpace(directory))
                return;
            // Record only fixture body and allowlisted response fields. Authentication headers and cookies stay out.
            using var payload = await ReadJson(response);
            receipts.Add(new
            {
                Scenario = scenario, Method = method, Path = TreeRoute,
                RequestContentType = mediaType, RequestBytes = body is null ? 0 : Encoding.UTF8.GetByteCount(body),
                RequestBody = body?.Length <= 64 ? body : null, Status = (int)response.StatusCode,
                CacheControl = response.Headers.CacheControl?.ToString(), Allow = response.Content.Headers.Allow.ToArray(),
                ContentType = response.Content.Headers.ContentType?.MediaType, Response = payload.RootElement.Clone()
            });
        }
    }

    private static async Task AssertCapability(HttpClient api, bool expected)
    {
        using var response = await api.GetAsync("/api/v1/me", Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var me = await ReadJson(response);
        Assert.Equal(expected, me.RootElement.GetProperty("Operations").EnumerateArray()
            .Any(operation => operation.GetString() == "AdminPermissionTree"));
    }

    private async Task<string> SignIn(HttpClient browser, FixtureUser user, string scope)
    {
        var request = AuthorizationRequest.Create(scope: scope);
        var code = await GrantCode(browser, user, request);
        using var response = await ExchangeCode(browser, code, request.Verifier);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var data = await ReadJson(response);
        return data.RootElement.GetProperty("access_token").GetString()!;
    }

    private HttpClient BearerClient(string token)
    {
        var api = fixture.CreateClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return api;
    }

    private static async Task<SortedDictionary<string, (string Title, string Implies, bool CanGrant)>> ReadTree(HttpClient api)
    {
        using var response = await Post(api, TreeRoute, "{}");
        await AssertStatus(response, HttpStatusCode.OK);
        using var result = await ReadJson(response);
        Assert.Equal("Roots", Assert.Single(result.RootElement.EnumerateObject()).Name);
        var leaves = new SortedDictionary<string, (string Title, string Implies, bool CanGrant)>(StringComparer.Ordinal);
        Visit(result.RootElement.GetProperty("Roots"), "");
        return leaves;

        void Visit(JsonElement nodes, string prefix)
        {
            var keys = nodes.EnumerateArray().Select(node => node.GetProperty("Key").GetString()!).ToArray();
            Assert.Equal(keys.Order(StringComparer.Ordinal), keys);
            foreach (var node in nodes.EnumerateArray())
            {
                Assert.Equal(["CanGrant", "Children", "Implies", "IsGroup", "Key", "Title"],
                    node.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
                var key = node.GetProperty("Key").GetString()!;
                Assert.StartsWith(prefix, key, StringComparison.OrdinalIgnoreCase);
                var children = node.GetProperty("Children");
                if (node.GetProperty("IsGroup").GetBoolean())
                {
                    Assert.EndsWith(":", key);
                    Assert.False(node.GetProperty("CanGrant").GetBoolean());
                    Assert.Empty(node.GetProperty("Implies").EnumerateArray());
                    Assert.NotEmpty(children.EnumerateArray());
                    Visit(children, key);
                }
                else
                {
                    Assert.Empty(children.EnumerateArray());
                    leaves.Add(key, Metadata(node));
                }
            }
        }
    }

    private static (string Title, string Implies, bool CanGrant) Metadata(JsonElement entry) =>
        (entry.GetProperty("Title").GetString()!, entry.GetProperty("Implies").GetRawText(),
            entry.GetProperty("CanGrant").GetBoolean());

    private static async Task AssertPost(HttpClient api, string json, HttpStatusCode status, string? error = null,
        string mediaType = "application/json")
    {
        using var response = await Post(api, TreeRoute, json, mediaType);
        await AssertStatus(response, status, error);
    }

    private static async Task AssertStatus(HttpResponseMessage response, HttpStatusCode status, string? error = null)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        if (error is null)
            return;
        using var data = await ReadJson(response);
        Assert.Equal(error, data.RootElement.GetProperty("Error").GetProperty("Code").GetString());
    }

    private static async Task<HttpResponseMessage> Post(HttpClient api, string path, string body,
        string mediaType = "application/json")
    {
        using var content = new StringContent(body, Encoding.UTF8, mediaType);
        return await api.PostAsync(path, content, Cancellation);
    }
}
