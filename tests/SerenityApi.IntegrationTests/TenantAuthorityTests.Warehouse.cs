using Microsoft.Data.SqlClient;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class TenantAuthorityTests
{
    [Fact]
    public async Task WarehouseReadCombinesTenantOwnerPagingAndClientFilters()
    {
        var (a, b, aOnly, bOnly, both) = await Seed();
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        using var legacy = fixture.CreateClient();
        var sessionA = await Issue(browser, both, a);
        var requestB = Request(b);
        var codeB = await Consent(browser, requestB);
        using var exchangeB = await ExchangeCode(browser, codeB, requestB.Verifier, TenantClient);
        var sessionB = await ReadPair(exchangeB);
        var legacyToken = await GrantAccessToken(legacy, both);
        var sharedA = Guid.NewGuid();
        var ownedA = Guid.NewGuid();
        var hiddenA = Guid.NewGuid();
        var sharedB = Guid.NewGuid();
        var unassigned = Guid.NewGuid();
        var tag = "WA" + Guid.NewGuid().ToString("N")[..10];
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        await SeedWarehousePermissions(sql, a, b, both.Id);
        await Sql(sql, """
            INSERT dbo.Warehouses (WarehouseId, TenantId, ReadOwnerUserId, Code, Name) VALUES
                (@sharedA, @a, NULL, @tag + '1', @tag + ' Alpha'),
                (@ownedA, @a, @both, @tag + '2', @tag + ' Bravo'),
                (@hiddenA, @a, @other, @tag + '3', @tag + ' Charlie'),
                (@sharedB, @b, NULL, @tag + '4', @tag + ' Delta'),
                (@unassigned, NULL, NULL, @tag + '5', @tag + ' Echo');
            """, new("@sharedA", sharedA), new("@ownedA", ownedA), new("@hiddenA", hiddenA), new("@sharedB", sharedB),
            new("@unassigned", unassigned), new("@a", a), new("@b", b), new("@both", both.Id), new("@other", aOnly.Id), new("@tag", tag));

        await AssertWarehousePage(api, sessionA.Access, "List", new { ContainsText = tag, Sort = new[] { "Code" }, Take = 1 }, [sharedA], 2);
        await AssertWarehousePage(api, sessionA.Access, "List", new { ContainsText = tag, Sort = new[] { "Code" }, Skip = 1, Take = 1 }, [ownedA], 2);
        await AssertWarehousePage(api, sessionA.Access, "List", new { EqualityFilter = new { Code = tag + "4" } }, [], 0);
        await AssertWarehousePage(api, sessionB.Access, "List", new { ContainsText = tag }, [sharedB], 1);
        await AssertWarehousePage(api, sessionA.Access, "Lookup", new { Search = tag }, [sharedA, ownedA]);
        await AssertWarehousePage(api, sessionB.Access, "Lookup", new { Search = tag }, [sharedB]);
        await AssertWarehousePage(api, legacyToken, "List", new { ContainsText = tag }, [unassigned], 1, legacyRoute: true);

        using var owned = await PostWarehouse(api, sessionA.Access, "Retrieve", new { EntityId = ownedA });
        Assert.Equal(HttpStatusCode.OK, owned.StatusCode);
        using var ownBody = await ReadJson(owned);
        Assert.Equal(ownedA, ownBody.RootElement.GetProperty("Entity").GetProperty("WarehouseId").GetGuid());
        foreach (var unavailable in new[] { hiddenA, sharedB, unassigned, Guid.NewGuid() })
        {
            using var missing = await PostWarehouse(api, sessionA.Access, "Retrieve", new { EntityId = unavailable });
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            using var missingBody = await ReadJson(missing);
            Assert.False(missingBody.RootElement.TryGetProperty("Entity", out _));
        }
        using var legacyMissing = await PostWarehouse(api, legacyToken, "Retrieve", new { EntityId = sharedB }, legacyRoute: true);
        Assert.Equal(HttpStatusCode.NotFound, legacyMissing.StatusCode);
        using var injection = await PostWarehouse(api, sessionA.Access, "List", new { EqualityFilter = new { TenantId = b } });
        Assert.Equal(HttpStatusCode.BadRequest, injection.StatusCode);
        using var legacyDenied = await PostWarehouse(api, legacyToken, "List", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, legacyDenied.StatusCode);
    }

    private static async Task AssertWarehousePage(HttpClient api, string token, string operation, object request,
        Guid[] expected, int? total = null, bool legacyRoute = false)
    {
        using var response = await PostWarehouse(api, token, operation, request, legacyRoute);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await ReadJson(response);
        var page = json.RootElement;
        Assert.Equal(expected, page.GetProperty("Entities").EnumerateArray().Select(row => row.GetProperty("WarehouseId").GetGuid()));
        Assert.All(page.GetProperty("Entities").EnumerateArray(), row => Assert.False(row.TryGetProperty("TenantId", out _)));
        if (total is { } count)
            Assert.Equal(count, page.GetProperty("TotalCount").GetInt32());
        RecordReceipt("warehouse-page", "http", new { operation, legacyRoute, Status = (int)response.StatusCode, Body = page });
    }

    private static async Task<HttpResponseMessage> PostWarehouse(HttpClient api, string token, string operation,
        object body, bool legacyRoute = false)
    {
        var version = legacyRoute ? "v1" : "v2";
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/{version}/Warehouse/{operation}")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(body, options: JsonSerializerOptions.Default)
        };
        return await api.SendAsync(request, Cancellation);
    }
}
