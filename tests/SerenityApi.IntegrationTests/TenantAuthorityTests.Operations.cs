using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using SerenityApi.Initialization;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class TenantAuthorityTests
{
    [Fact]
    public async Task ConcurrentTenantAdminMutationsCommitAllRevisionsAndAuditRows()
    {
        var (a, _, aOnly, _, _) = await Seed();
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var admin = await Issue(browser, aOnly, a);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        await Sql(sql, """
            INSERT dbo.TenantUserPermissions (TenantId, UserId, PermissionKey, Granted) VALUES (@tenant, @user, N'Tenant:Admin', 1);
            """, new("@tenant", a), new("@user", aOnly.Id));

        const int mutations = 8;
        await Task.WhenAll(Enumerable.Range(0, mutations).Select(async index =>
        {
            using var response = await PostTenantAdministration(api, admin.Access, "Role/Create", new { RoleName = $"Concurrent role {index}" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }));
        using var result = sql.CreateCommand();
        result.CommandText = """
            SELECT PermissionRevision,
                (SELECT COUNT(*) FROM dbo.TenantRoles WHERE TenantId = @tenant),
                (SELECT COUNT(*) FROM dbo.TenantAdministrationAudit WHERE TenantId = @tenant AND ActorUserId = @actor)
            FROM dbo.Tenants WHERE TenantId = @tenant;
            """;
        result.Parameters.AddRange(new SqlParameter[] { new("@tenant", a), new("@actor", aOnly.Id) });
        await using var row = await result.ExecuteReaderAsync(Cancellation);
        Assert.True(await row.ReadAsync(Cancellation));
        Assert.Equal(((long)mutations, mutations, mutations), (row.GetInt64(0), row.GetInt32(1), row.GetInt32(2)));
        RecordReceipt("parallel-tenant-admin-writes", "http-sql", new { StatusOk = mutations, Roles = row.GetInt32(1),
            PermissionRevision = row.GetInt64(0), AuditRows = row.GetInt32(2) });
    }

    [Fact]
    public async Task WarehouseLookupSeeksTenantPartitionAndIsolatesParallelRequestsAfterRestart()
    {
        await using var loadFixture = new TenantProofFixture { WarehouseCutover = true };
        await loadFixture.InitializeAsync();
        var (a, b, aOnly, _, both) = await Seed(loadFixture);
        using var browser = loadFixture.CreateClient();
        var tokenA = await Issue(browser, both, a);
        var requestB = Request(b);
        var codeB = await Consent(browser, requestB);
        using var exchangeB = await ExchangeCode(browser, codeB, requestB.Verifier, TenantClient);
        var tokenB = await ReadPair(exchangeB);
        var prefixA = "OPS-A-" + Guid.NewGuid().ToString("N")[..8];
        var prefixB = "OPS-B-" + Guid.NewGuid().ToString("N")[..8];
        await using var sql = new SqlConnection(loadFixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        await SeedWarehousePermissions(sql, a, b, both.Id);
        await using (var master = new SqlConnection(new SqlConnectionStringBuilder(loadFixture.ConnectionString) { InitialCatalog = "master" }.ConnectionString))
        {
            await master.OpenAsync(Cancellation);
            await sql.CloseAsync();
            await Sql(master, $"ALTER DATABASE [{loadFixture.DatabaseName}] SET RESTRICTED_USER WITH ROLLBACK IMMEDIATE;");
            try
            {
                await sql.OpenAsync(Cancellation);
                await WarehouseTenantPreparationTests.BackfillCutoverFixtureAsync(loadFixture, sql, a);
                BootstrapMigrations.ApplyTenantWarehouseCutover(loadFixture.Host.Services);
            }
            finally
            {
                await sql.CloseAsync();
                await Sql(master, $"ALTER DATABASE [{loadFixture.DatabaseName}] SET MULTI_USER;");
            }
            await sql.OpenAsync(Cancellation);
        }
        await Sql(sql, """
            WITH digits AS (
                SELECT n FROM (VALUES (0), (1), (2), (3), (4), (5), (6), (7), (8), (9)) AS valueset(n)
            ), numbers AS (
                SELECT 1 + units.n + tens.n * 10 + hundreds.n * 100 + thousands.n * 1000 AS n
                FROM digits units CROSS JOIN digits tens CROSS JOIN digits hundreds CROSS JOIN digits thousands
                WHERE thousands.n < 4
            )
            INSERT dbo.Warehouses (TenantId, WarehouseId, Code, Name, ReadOwnerUserId)
            SELECT partition.TenantId, NEWID(), CONCAT(partition.Prefix, n.n), CONCAT(partition.Prefix, RIGHT(CONCAT('0000', n.n), 4)),
                CASE WHEN n.n % 2 = 0 THEN @other ELSE NULL END
            FROM numbers AS n CROSS JOIN (VALUES (@a, @prefixA), (@b, @prefixB)) partition(TenantId, Prefix);
            """, new("@a", a), new("@b", b), new("@prefixA", prefixA), new("@prefixB", prefixB), new("@other", aOnly.Id));
        var baseline = await MeasureLookupAsync(sql, a, both.Id, clusteredOnly: true);
        var qualified = await MeasureLookupAsync(sql, a, both.Id, clusteredOnly: false);
        Assert.Contains("Index Seek", qualified.Plan, StringComparison.Ordinal);
        Assert.Contains("IX_Warehouses_Tenant_Name", qualified.Plan, StringComparison.Ordinal);
        Assert.True(qualified.Reads < baseline.Reads, $"Projected lookup used {qualified.Reads} reads versus {baseline.Reads} clustered reads.");

        var parallelQueries = Enumerable.Range(0, 24).Select(i => (i & 1) == 0
            ? (tokenA.Access, Prefix: prefixA) : (tokenB.Access, Prefix: prefixB)).ToArray();
        var began = Stopwatch.GetTimestamp();
        await RunQueriesAsync();
        await loadFixture.RestartAsync(Cancellation);
        await RunQueriesAsync();
        RecordReceipt("warehouse-load-and-plan", "http-sql", new
        {
            TotalRowsSeeded = 8000, StatusOk = 48, ParallelRequestsPerWave = 24, RestartCount = 1,
            ElapsedMilliseconds = Stopwatch.GetElapsedTime(began).TotalMilliseconds,
            BaselineLogicalReads = baseline.Reads, QualifiedLogicalReads = qualified.Reads,
            Index = "IX_Warehouses_Tenant_Name", PlanOperator = "Index Seek"
        });

        async Task RunQueriesAsync()
        {
            using var api = loadFixture.CreateClient();
            await Task.WhenAll(parallelQueries.Select(async query =>
            {
                using var response = await PostWarehouse(api, query.Access, "Lookup", new { Take = 10 });
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                using var body = await ReadJson(response);
                var warehouses = body.RootElement.GetProperty("Entities").EnumerateArray().ToArray();
                Assert.Equal(10, warehouses.Length);
                Assert.All(warehouses, warehouse => Assert.StartsWith(query.Prefix, warehouse.GetProperty("Name").GetString(), StringComparison.Ordinal));
                Assert.True(body.RootElement.GetProperty("More").GetBoolean());
            }));
        }
    }

    [Fact]
    public async Task TenantCutoverProfileOnlyAddsAuthorizedMutationRoutes()
    {
        await using var cutover = fixture.Host.WithWebHostBuilder(builder => builder.UseSetting("Warehouse:EnableTenantCutover", "true"));
        using var client = cutover.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
        var ordinary = Routes(fixture.Host.Services);
        var cutoverRoutes = Routes(cutover.Services);
        Assert.Equal(new[] { "POST /api/v2/Warehouse/Create", "POST /api/v2/Warehouse/Delete", "POST /api/v2/Warehouse/Update" },
            cutoverRoutes.Except(ordinary).Order(StringComparer.Ordinal));
        Assert.Equal(ordinary.Where(route => route.Contains("/api/v1/Warehouse/", StringComparison.Ordinal) || route == "GET /openapi/api-v1.json")
            .Order(StringComparer.Ordinal), ordinary.Except(cutoverRoutes).Order(StringComparer.Ordinal));

        foreach (var route in cutoverRoutes.Where(route => route.Contains(" /api/v2/", StringComparison.Ordinal)))
        {
            var parts = route.Split(' ', 2);
            using var request = new HttpRequestMessage(new HttpMethod(parts[0]), parts[1]);
            using var rejected = await client.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        }
        using (var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/v2/me"))
        {
            preflight.Headers.Add("Origin", "http://127.0.0.1:4173");
            preflight.Headers.Add("Access-Control-Request-Method", "GET");
            preflight.Headers.Add("Access-Control-Request-Headers", "authorization,x-tenant-id");
            using var allowed = await client.SendAsync(preflight, Cancellation);
            Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
            Assert.Contains("X-Tenant-Id", Assert.Single(allowed.Headers.GetValues("Access-Control-Allow-Headers")), StringComparison.OrdinalIgnoreCase);
        }

        foreach (var path in new[] { "/Services/Administration/User/List", "/DynamicData/UserData", "/DynJS.axd/Lookup.Warehouse-Warehouse.js",
            "/File/Upload", "/Administration/User", "/api/v2/Warehouse/Export", "/api/v1/Warehouse/Create" })
        {
            using var get = await client.GetAsync(path, Cancellation);
            using var post = await client.PostAsync(path, null, Cancellation);
            Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        }
        RecordReceipt("tenant-development-routes", "route-inventory", ordinary.Order(StringComparer.Ordinal).ToArray());
        RecordReceipt("tenant-cutover-routes", "route-inventory", cutoverRoutes.Order(StringComparer.Ordinal).ToArray());
    }

    private static async Task<(int Reads, string Plan)> MeasureLookupAsync(SqlConnection sql, Guid tenantId, int userId, bool clusteredOnly)
    {
        var reads = new List<int>();
        void Capture(object? sender, SqlInfoMessageEventArgs args)
        {
            foreach (Match match in Regex.Matches(args.Message, @"Table 'Warehouses'[^\r\n]*?logical reads (\d+)", RegexOptions.CultureInvariant))
                reads.Add(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
        }
        sql.InfoMessage += Capture;
        try
        {
            using var command = sql.CreateCommand();
            var hint = clusteredOnly ? "WITH (INDEX(1))" : "";
            command.CommandText = $"""
                SET STATISTICS IO ON;
                SET STATISTICS XML ON;
                SELECT TOP (51) WarehouseId, Name FROM dbo.Warehouses {hint}
                    WHERE TenantId = @tenant AND (ReadOwnerUserId IS NULL OR ReadOwnerUserId = @user)
                    ORDER BY Name, WarehouseId OPTION (RECOMPILE);
                SET STATISTICS XML OFF;
                SET STATISTICS IO OFF;
                """;
            command.Parameters.AddWithValue("@tenant", tenantId);
            command.Parameters.AddWithValue("@user", userId);
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            while (await reader.ReadAsync(Cancellation)) { }
            Assert.True(await reader.NextResultAsync(Cancellation));
            Assert.True(await reader.ReadAsync(Cancellation));
            var plan = reader.GetString(0);
            while (await reader.NextResultAsync(Cancellation)) { }
            return (Assert.Single(reads), plan);
        }
        finally
        {
            sql.InfoMessage -= Capture;
        }
    }
}
