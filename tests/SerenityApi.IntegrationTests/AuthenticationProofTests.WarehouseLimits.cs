using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Data.SqlClient.Diagnostics;
using Microsoft.Extensions.Configuration;
using System.Diagnostics;
using System.Net;
using System.Text;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    [Fact]
    public async Task WarehouseLimitsApplyPagingAndCountsOnSqlServer()
    {
        var user = await CreateUser("warehouse-page", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var token = await GrantAccessToken(browser, user);
        var prefix = $"Page{Guid.NewGuid():N}"[..16];

        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var seed = connection.CreateCommand();
        seed.CommandText = """
            WITH Numbers AS (
                SELECT 1 AS N
                UNION ALL
                SELECT N + 1 FROM Numbers WHERE N < 205
            )
            INSERT INTO dbo.Warehouses (WarehouseId, Code, Name)
            SELECT CONVERT(uniqueidentifier, '11111111-0000-4000-8000-' + RIGHT(REPLICATE('0', 12) + CAST(N AS varchar(3)), 12)),
                   @prefix + RIGHT('000' + CAST(N AS varchar(3)), 3), @prefix
            FROM Numbers OPTION (MAXRECURSION 205);
            """;
        seed.Parameters.AddWithValue("@prefix", prefix);
        await seed.ExecuteNonQueryAsync(Cancellation);
        try
        {
            var options = Enumerable.Range(1, 205)
                .Select(number => (Guid.Parse($"11111111-0000-4000-8000-{number:D12}"), prefix)).ToArray();
            await AssertLookupPage(api, token, $$"""{"Search":"{{prefix}}","Take":501}""",
                0, 200, true, options[..200]);
            await AssertLookupPage(api, token, $$"""{"Search":"{{prefix}}","Skip":200,"Take":200}""",
                200, 200, false, options[200..]);
            foreach (var (paging, skip, take, entityCount, total, more) in new (string, int, int, int, int, bool?)[]
            {
                ("", 0, 50, 50, 205, null),
                (""" ,"Take":null """, 0, 50, 50, 205, null),
                (""" ,"Take":0 """, 0, 50, 50, 205, null),
                (""" ,"Take":2147483647 """, 0, 200, 200, 205, null),
                (""" ,"Skip":200,"Take":200 """, 200, 200, 5, 205, null),
                (""" ,"Take":200,"ExcludeTotalCount":true """, 0, 200, 200, 0, null),
                (""" ,"Take":200,"IncludeMore":true """, 0, 200, 200, 0, true),
                (""" ,"Skip":200,"Take":200,"IncludeMore":true """, 200, 200, 5, 0, false),
                (""" ,"Skip":2147483647,"Take":200,"IncludeMore":true """, int.MaxValue, 200, 0, 0, false)
            })
            {
                using var response = await SendWarehouseJson(api, token, WarehouseList,
                    $$"""{"ContainsText":"{{prefix}}","Sort":["Name"]{{paging}}}""");
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var body = await ReadJson(response);
                var page = body.RootElement;
                var entities = page.GetProperty("Entities");
                Assert.Equal(entityCount, entities.GetArrayLength());
                if (entityCount > 0)
                {
                    Assert.Equal(prefix + (skip + 1).ToString("D3"), entities[0].GetProperty("Code").GetString());
                    Assert.Equal(prefix + (skip + entityCount).ToString("D3"),
                        entities[entityCount - 1].GetProperty("Code").GetString());
                }
                Assert.Equal(skip, page.GetProperty("Skip").GetInt32());
                Assert.Equal(take, page.GetProperty("Take").GetInt32());
                Assert.Equal(total, page.GetProperty("TotalCount").GetInt32());
                Assert.Equal(more, page.TryGetProperty("More", out var moreValue) ? moreValue.GetBoolean() : (bool?)null);
            }
        }
        finally
        {
            using var cleanup = connection.CreateCommand();
            cleanup.CommandText = "DELETE FROM dbo.Warehouses WHERE Name = @prefix";
            cleanup.Parameters.AddWithValue("@prefix", prefix);
            await cleanup.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WarehouseLimitsRejectRequestsOutsidePublishedQueryPolicy()
    {
        var user = await CreateUser("warehouse-query", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var token = await GrantAccessToken(browser, user);
        using var commands = new LookupCommandObserver(fixture.DatabaseName);
        using var allowed = await SendWarehouseJson(api, token, WarehouseList, "{}");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.True(commands.Count > 0, "The observer must see a real Warehouse query.");
        Assert.Equal(5, commands.LastTimeout);
        var validQueryCount = commands.Count;

        var listBodies = new[]
        {
            """{"Take":-1}""",
            """{"Skip":-1}""",
            """{"IncludeDeleted":false}""",
            """{"DistinctFields":["Code"]}""",
            """{"Aggregates":[]}""",
            """{"GroupBy":[]}""",
            """{"ColumnSelection":null}""",
            """{"ExportColumns":["Code"]}""",
            """{"pagingLimitsSuppressed":true}""",
            """{"SuppressPagingLimits":true}""",
            """{"ContainsField":"Note","ContainsText":"Synthetic"}""",
            """{"Sort":["ReadOwnerUserId"]}""",
            """{"Sort":["Name","Name desc"]}""",
            """{"Sort":["Name","Code","Note","WarehouseId","Name desc"]}""",
            """{"IncludeColumns":["ReadOwnerUserId"]}""",
            """{"ExcludeColumns":["ReadOwnerUserId"]}""",
            """{"ExcludeColumns":["Code","Name","Note","WarehouseId"]}""",
            """{"EqualityFilter":{"ReadOwnerUserId":null}}""",
            """{"EqualityFilter":{"WarehouseId":"bad-id"}}""",
            """{"EqualityFilter":{"Name":["a","b"]}}""",
            """{"Criteria":[["ReadOwnerUserId"],"=","123"]}""",
            """{"Criteria":[["WarehouseId"],"=","bad-id"]}""",
            """{"Criteria":[["Name"],"=",[["Code"],"=","a"]]}""",
            """{"Criteria":[[["Name"],"=","a"],"or",[["Name"],"=","b"]]}""",
            """{"Criteria":[["Code","Name"],"=","a"]}""",
            """{"Criteria":[["Name"],"=","\uD800"]}""",
            $$"""{"Criteria":[["Code"],"=","{{new string('a', 33)}}"]}""",
            $$"""{"ContainsText":"{{new string('a', 257)}}"}"""
        };

        foreach (var body in listBodies)
        {
            using var response = await SendWarehouseJson(api, token, WarehouseList, body);
            await AssertBoundaryError(response, HttpStatusCode.BadRequest, "InvalidRequest");
        }

        const string retrieve = "/api/v1/Warehouse/Retrieve";
        foreach (var body in new[]
        {
            """{"EntityId":"00000000-0000-4000-8000-000000000001","ColumnSelection":null}""",
            """{"EntityId":"00000000-0000-4000-8000-000000000001","IncludeColumns":["ReadOwnerUserId"]}""",
            """{"EntityId":"bad-id"}"""
        })
        {
            using var response = await SendWarehouseJson(api, token, retrieve, body);
            await AssertBoundaryError(response, HttpStatusCode.BadRequest, "InvalidRequest");
        }

        Assert.Equal(validQueryCount, commands.Count);
    }

    [Fact]
    public async Task WarehouseLimitsApplyConfiguredByteCapWithoutContentLength()
    {
        var user = await CreateUser("warehouse-body", allowRead: true);
        using var browser = fixture.CreateClient();
        var token = await GrantAccessToken(browser, user);
        await using var host = fixture.Host.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Warehouse:MaxJsonBodyBytes"] = "64" })));
        using var api = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

        using var exact = await SendWarehouseJson(api, token, WarehouseList, "{}" + new string(' ', 62));
        Assert.Equal(HttpStatusCode.OK, exact.StatusCode);
        using var tooLarge = await SendWarehouseJson(api, token, WarehouseList, "{}" + new string(' ', 63));
        await AssertBoundaryError(tooLarge, HttpStatusCode.RequestEntityTooLarge, "RequestTooLarge");

        using var unknownLength = new UnknownLengthJsonContent($$"""{"ContainsText":"{{new string('á', 30)}}"}""");
        Assert.Null(unknownLength.Headers.ContentLength);
        using var chunked = await SendBearerRequest(api, token, HttpMethod.Post, WarehouseList, unknownLength);
        await AssertBoundaryError(chunked, HttpStatusCode.RequestEntityTooLarge, "RequestTooLarge");
    }

    private static Task<HttpResponseMessage> SendWarehouseJson(HttpClient api, string token, string path, string body) =>
        SendBearerRequest(api, token, HttpMethod.Post, path, new StringContent(body, Encoding.UTF8, "application/json"));

    private sealed class UnknownLengthJsonContent : StringContent
    {
        public UnknownLengthJsonContent(string body) : base(body, Encoding.UTF8, "application/json") { }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    internal sealed class LookupCommandObserver : IDisposable, IObserver<DiagnosticListener>,
        IObserver<KeyValuePair<string, object?>>
    {
        private readonly string databaseName;
        private readonly string sqlFragment;
        private readonly IDisposable listeners;
        private IDisposable? commands;
        private int count;
        private int lastTimeout;

        public LookupCommandObserver(string databaseName, string sqlFragment = "Warehouses")
        {
            this.databaseName = databaseName;
            this.sqlFragment = sqlFragment;
            listeners = DiagnosticListener.AllListeners.Subscribe(this);
        }

        public int Count => Volatile.Read(ref count);
        public int LastTimeout => Volatile.Read(ref lastTimeout);

        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "SqlClientDiagnosticListener")
                commands = listener.Subscribe(this, name => name == "Microsoft.Data.SqlClient.WriteCommandBefore");
        }

        public void OnNext(KeyValuePair<string, object?> entry)
        {
            if (entry.Value is SqlClientCommandBefore { Command: { } command } &&
                command.Connection?.Database == databaseName &&
                command.CommandText.Contains(sqlFragment, StringComparison.OrdinalIgnoreCase))
            {
                Volatile.Write(ref lastTimeout, command.CommandTimeout);
                Interlocked.Increment(ref count);
            }
        }

        public void OnCompleted() { }
        public void OnError(Exception error) { }

        public void Dispose()
        {
            listeners.Dispose();
            commands?.Dispose();
        }
    }
}
