using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    private const string WarehouseLookup = "/api/v1/Warehouse/Lookup";
    private const string WarehouseRetrieve = "/api/v1/Warehouse/Retrieve";

    [Fact]
    public async Task WarehouseLookupUsesBearerAndRequiresReadPermission()
    {
        var reader = await CreateUser("lookup-reader", allowRead: true);
        var denied = await CreateUser("lookup-denied", allowRead: false);
        using var readerBrowser = fixture.CreateClient();
        using var deniedBrowser = fixture.CreateClient();
        var readerToken = await GrantAccessToken(readerBrowser, reader);
        var deniedToken = await GrantAccessToken(deniedBrowser, denied);

        using var cookieOnly = await SendWarehouseRead(readerBrowser, WarehouseLookup, "{}");
        await AssertBearerChallenge(cookieOnly);
        using var forbidden = await SendWarehouseRead(readerBrowser, WarehouseLookup, "{}", deniedToken);
        await AssertBoundaryError(forbidden, HttpStatusCode.Forbidden, "AccessDenied");
        await AssertLookupPage(deniedBrowser, readerToken, "{}", 0, 50, false,
            (Guid.Parse("00000000-0000-4000-8000-000000000001"), "Synthetic Warehouse"));

        await using var sql = await OpenSql();
        await ChangePermission(sql,
            "DELETE dbo.UserPermissions WHERE UserId = @user AND PermissionKey = 'Warehouse:Read';",
            reader.Id, roleId: 0);
        using var commands = new LookupCommandObserver(fixture.DatabaseName);
        using var removed = await SendWarehouseRead(readerBrowser, WarehouseLookup, "{}", readerToken);
        await AssertBoundaryError(removed, HttpStatusCode.Forbidden, "AccessDenied");
        Assert.Equal(0, commands.Count);
    }

    [Fact]
    public async Task WarehouseLookupKeepsRecordScopeAcrossPagingAndWarmRequests()
    {
        var first = await CreateUser("lookup-first", allowRead: true);
        var second = await CreateUser("lookup-second", allowRead: true);
        using var firstBrowser = fixture.CreateClient();
        using var secondBrowser = fixture.CreateClient();
        var firstToken = await GrantAccessToken(firstBrowser, first);
        var secondToken = await GrantAccessToken(secondBrowser, second);
        using var api = fixture.CreateClient();
        var firstId = Guid.Parse("00000000-0000-4000-8000-000000000101");
        var nextId = Guid.Parse("00000000-0000-4000-8000-000000000102");
        var secondId = Guid.Parse("00000000-0000-4000-8000-000000000103");
        var earliestId = Guid.Parse("00000000-0000-4000-8000-000000000104");
        const string sharedLabel = "Lookup fixture restricted";
        const string earliestLabel = "Lookup fixture earlier";
        await using var connection = await OpenSql();
        try
        {
            using var seed = connection.CreateCommand();
            seed.CommandText = """
                INSERT INTO dbo.Warehouses (WarehouseId, Code, Name, Note, ReadOwnerUserId) VALUES
                    (@firstId, 'LK-A1', @label, 'Private fixture note', @firstUserId),
                    (@nextId, 'LK-A2', @label, 'Private fixture note', @firstUserId),
                    (@earliestId, 'LK-A3', @earliestLabel, 'Private fixture note', @firstUserId),
                    (@secondId, 'LK-B', @label, 'Private fixture note', @secondUserId);
                """;
            seed.Parameters.AddWithValue("@firstId", firstId);
            seed.Parameters.AddWithValue("@nextId", nextId);
            seed.Parameters.AddWithValue("@secondId", secondId);
            seed.Parameters.AddWithValue("@earliestId", earliestId);
            seed.Parameters.AddWithValue("@firstUserId", first.Id);
            seed.Parameters.AddWithValue("@secondUserId", second.Id);
            seed.Parameters.AddWithValue("@label", sharedLabel);
            seed.Parameters.AddWithValue("@earliestLabel", earliestLabel);
            Assert.Equal(4, await seed.ExecuteNonQueryAsync(Cancellation));

            const string search = """{"Search":" Lookup fixture ","Take":1}""";
            await AssertLookupPage(api, firstToken, search, 0, 1, true, (earliestId, earliestLabel));
            await AssertLookupPage(api, secondToken, search, 0, 1, false, (secondId, sharedLabel));
            await AssertLookupPage(api, firstToken, search, 0, 1, true, (earliestId, earliestLabel));
            await AssertLookupPage(api, firstToken, """{"Search":"Lookup fixture","Skip":1,"Take":1}""",
                1, 1, true, (firstId, sharedLabel));
            await AssertLookupPage(api, firstToken, """{"Search":"Lookup fixture","Skip":2,"Take":1}""",
                2, 1, false, (nextId, sharedLabel));
            await AssertLookupPage(api, firstToken, """{"Search":"LK-B"}""", 0, 50, false);
            await AssertLookupPage(api, secondToken, """{"Search":"LK-B"}""", 0, 50, false, (secondId, sharedLabel));
            await AssertLookupPage(api, secondToken, """{"Search":"Private fixture note"}""", 0, 50, false);

            using var list = await SendWarehouseRead(api, WarehouseList, """{"ContainsText":"Lookup fixture"}""", firstToken);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            using var listBody = await ReadJson(list);
            Assert.Equal(new[] { firstId, nextId, earliestId }, listBody.RootElement.GetProperty("Entities").EnumerateArray()
                .Select(row => row.GetProperty("WarehouseId").GetGuid()).Order());
            Assert.Equal(3, listBody.RootElement.GetProperty("TotalCount").GetInt32());

            var listScopedId = JsonSerializer.Serialize(new { EqualityFilter = new { WarehouseId = secondId } });
            using var noMatch = await SendWarehouseRead(api, WarehouseList, listScopedId, firstToken);
            Assert.Equal(HttpStatusCode.OK, noMatch.StatusCode);
            using var noMatchBody = await ReadJson(noMatch);
            Assert.Empty(noMatchBody.RootElement.GetProperty("Entities").EnumerateArray());

            var retrieveBody = JsonSerializer.Serialize(new { EntityId = secondId });
            using var absent = await SendWarehouseRead(api, WarehouseRetrieve, retrieveBody, firstToken);
            await AssertBoundaryError(absent, HttpStatusCode.NotFound, "EntityNotFound");
            using var visible = await SendWarehouseRead(api, WarehouseRetrieve, retrieveBody, secondToken);
            Assert.Equal(HttpStatusCode.OK, visible.StatusCode);
            using var visibleBody = await ReadJson(visible);
            Assert.Equal(secondId, visibleBody.RootElement.GetProperty("Entity").GetProperty("WarehouseId").GetGuid());
        }
        finally
        {
            using var cleanup = connection.CreateCommand();
            cleanup.CommandText = "DELETE FROM dbo.Warehouses WHERE WarehouseId IN (@firstId, @nextId, @secondId, @earliestId);";
            cleanup.Parameters.AddWithValue("@firstId", firstId);
            cleanup.Parameters.AddWithValue("@nextId", nextId);
            cleanup.Parameters.AddWithValue("@secondId", secondId);
            cleanup.Parameters.AddWithValue("@earliestId", earliestId);
            await cleanup.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WarehouseLookupBoundsSearchAndPaging()
    {
        var reader = await CreateUser("lookup-limits", allowRead: true);
        using var browser = fixture.CreateClient();
        var token = await GrantAccessToken(browser, reader);
        using var api = fixture.CreateClient();
        var shared = (Guid.Parse("00000000-0000-4000-8000-000000000001"), "Synthetic Warehouse");

        using var commands = new LookupCommandObserver(fixture.DatabaseName);
        await AssertLookupPage(api, token, """{"Search":null,"Skip":null,"Take":0}""", 0, 50, false, shared);
        await AssertLookupPage(api, token, """{"Take":501}""", 0, 200, false, shared);
        await AssertLookupPage(api, token, """{"Skip":1,"Take":1}""", 1, 1, false);
        await AssertLookupPage(api, token, JsonSerializer.Serialize(new { Search = new string('x', 100) }), 0, 50, false);
        await AssertLookupPage(api, token, """{"Search":"  ","Take":null}""", 0, 50, false, shared);
        await AssertLookupPage(api, token, """{"Skip":2147483647}""", int.MaxValue, 50, false);
        // The configured SQL collation can treat emoji as ignorable in LIKE, so include a nonmatching letter.
        var unicodeSearch = "x" + string.Concat(Enumerable.Repeat("😀", 99));
        await AssertLookupPage(api, token, JsonSerializer.Serialize(new { Search = unicodeSearch }), 0, 50, false);

        var validQueryCount = commands.Count;
        Assert.True(validQueryCount > 0);
        Assert.Equal(5, commands.LastTimeout);
        foreach (var body in new[]
        {
            """{"Skip":-1}""", """{"Take":-1}""", """{"IncludeColumns":["Note"]}""", """{"Search":""",
            JsonSerializer.Serialize(new { Search = new string('x', 101) }),
            JsonSerializer.Serialize(new { Search = unicodeSearch + "😀" })
        })
        {
            using var rejected = await SendWarehouseRead(api, WarehouseLookup, body, token);
            await AssertBoundaryError(rejected, HttpStatusCode.BadRequest, "InvalidRequest");
        }
        using var oversized = await SendWarehouseRead(api, WarehouseLookup, "{}" + new string(' ', 16383), token);
        await AssertBoundaryError(oversized, HttpStatusCode.RequestEntityTooLarge, "RequestTooLarge");
        Assert.Equal(validQueryCount, commands.Count);
    }

    private static async Task AssertLookupPage(HttpClient api, string token, string request, int skip, int take,
        bool more, params (Guid Id, string Name)[] expected)
    {
        using var response = await SendWarehouseRead(api, WarehouseLookup, request, token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Null(response.Headers.Age);
        using var body = await ReadJson(response);
        var page = body.RootElement;
        Assert.Equal(new[] { "Entities", "Skip", "Take", "More" },
            page.EnumerateObject().Select(property => property.Name));
        Assert.Equal(more, page.GetProperty("More").GetBoolean());
        Assert.Equal(skip, page.GetProperty("Skip").GetInt32());
        Assert.Equal(take, page.GetProperty("Take").GetInt32());
        Assert.Equal(expected, page.GetProperty("Entities").EnumerateArray().Select(row =>
        {
            Assert.Equal(new[] { "WarehouseId", "Name" },
                row.EnumerateObject().Select(property => property.Name));
            return (row.GetProperty("WarehouseId").GetGuid(), Assert.IsType<string>(row.GetProperty("Name").GetString()));
        }));
    }

    private static async Task<HttpResponseMessage> SendWarehouseRead(HttpClient api, string path, string body, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (token is not null)
            request.Headers.Authorization = new("Bearer", token);
        return await api.SendAsync(request, Cancellation);
    }
}
