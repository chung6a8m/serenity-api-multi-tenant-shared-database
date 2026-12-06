using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using SerenityApi.Initialization;
using System.Net;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class TenantAuthorityTests
{
    [Fact]
    public async Task CutoverKeepsWarehouseWritesWithinTenantAndEnforcesSqlKeys()
    {
        await using var fresh = new TenantProofFixture();
        await fresh.InitializeAsync();
        var (a, b, _, _, both) = await Seed(fresh);
        await using (var grants = new SqlConnection(fresh.ConnectionString))
        {
            await grants.OpenAsync(Cancellation);
            await SeedWarehousePermissions(grants, a, b, both.Id);
        }
        await using var host = fresh.Host.WithWebHostBuilder(builder =>
            builder.UseSetting("Warehouse:EnableTenantCutover", "true"));
        using var api = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new("https://localhost"), AllowAutoRedirect = false
        });
        using var browser = fresh.CreateClient();
        var sessionA = await Issue(browser, both, a);
        var requestB = Request(b);
        var codeB = await Consent(browser, requestB);
        using var exchangeB = await ExchangeCode(browser, codeB, requestB.Verifier, TenantClient);
        var sessionB = await ReadPair(exchangeB);
        var package = new { Entity = new { Code = "CUTOVER-X", Name = "Tenant warehouse" } };
        using var before = await PostWarehouse(api, sessionA.Access, "Create", package);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, before.StatusCode);
        using var unready = await api.GetAsync("/health/ready", Cancellation);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unready.StatusCode);

        await using var admin = new SqlConnection(new SqlConnectionStringBuilder(fresh.ConnectionString) { InitialCatalog = "master" }.ConnectionString);
        await admin.OpenAsync(Cancellation);
        var onlineRejected = Record.Exception(() => BootstrapMigrations.ApplyTenantWarehouseCutover(host.Services));
        Assert.Equal(51130, Assert.IsType<SqlException>(onlineRejected?.InnerException).Number);
        await Sql(admin, $"ALTER DATABASE [{fresh.DatabaseName}] SET RESTRICTED_USER WITH ROLLBACK IMMEDIATE;");
        try
        {
            var unassignedRejected = Record.Exception(() => BootstrapMigrations.ApplyTenantWarehouseCutover(host.Services));
            Assert.Equal(51131, Assert.IsType<SqlException>(unassignedRejected?.InnerException).Number);
            await using var backfill = new SqlConnection(fresh.ConnectionString);
            await backfill.OpenAsync(Cancellation);
            await WarehouseTenantPreparationTests.BackfillCutoverFixtureAsync(fresh, backfill, a);
            BootstrapMigrations.ApplyTenantWarehouseCutover(host.Services);
        }
        finally
        {
            await Sql(admin, $"ALTER DATABASE [{fresh.DatabaseName}] SET MULTI_USER;");
        }

        using var ready = await api.GetAsync("/health/ready", Cancellation);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        using var mismatchedHost = fresh.CreateClient();
        using var readinessMismatch = await mismatchedHost.GetAsync("/health/ready", Cancellation);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readinessMismatch.StatusCode);
        using var legacy = await PostWarehouse(api, sessionA.Access, "Create", package, legacyRoute: true);
        Assert.Equal(HttpStatusCode.NotFound, legacy.StatusCode);
        using var madeA = await PostWarehouse(api, sessionA.Access, "Create", package);
        using var madeB = await PostWarehouse(api, sessionB.Access, "Create", package);
        var (idA, versionA) = await ReadWarehouseWrite(madeA);
        var (idB, versionB) = await ReadWarehouseWrite(madeB);
        Assert.NotEqual(idA, idB);
        using var duplicate = await PostWarehouse(api, sessionA.Access, "Create", package);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var forged = await PostWarehouse(api, sessionA.Access, "Create",
            new { Entity = new { Code = "FORGED", Name = "Wrong tenant", TenantId = b } });
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        using var crossUpdate = await PostWarehouse(api, sessionA.Access, "Update",
            new { EntityId = idB, Version = versionB, Entity = new { Name = "Wrong tenant" } });
        Assert.Equal(HttpStatusCode.NotFound, crossUpdate.StatusCode);
        using var crossDelete = await PostWarehouse(api, sessionA.Access, "Delete", new { EntityId = idB, Version = versionB });
        Assert.Equal(HttpStatusCode.NotFound, crossDelete.StatusCode);
        var updateBody = new { EntityId = idA, Version = versionA, Entity = new { Name = "Updated A" } };
        var racingUpdates = await Task.WhenAll(PostWarehouse(api, sessionA.Access, "Update", updateBody),
            PostWarehouse(api, sessionA.Access, "Update", updateBody));
        using var updated = Assert.Single(racingUpdates, response => response.StatusCode == HttpStatusCode.OK);
        using var lostRace = Assert.Single(racingUpdates, response => response.StatusCode == HttpStatusCode.Conflict);
        var (updatedId, newVersion) = await ReadWarehouseWrite(updated);
        Assert.Equal(idA, updatedId);
        Assert.NotEqual(versionA, newVersion);
        using var oldVersion = await PostWarehouse(api, sessionA.Access, "Delete", new { EntityId = idA, Version = versionA });
        Assert.Equal(HttpStatusCode.Conflict, oldVersion.StatusCode);

        await using var sql = new SqlConnection(fresh.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using (var read = sql.CreateCommand())
        {
            read.CommandText = """
                SELECT TenantId, WarehouseId, Name, Version, CreatedByUserId, UpdatedByUserId
                FROM dbo.Warehouses WHERE Code=N'CUTOVER-X' ORDER BY Name;
                """;
            await using var rows = await read.ExecuteReaderAsync(Cancellation);
            Assert.True(await rows.ReadAsync(Cancellation));
            Assert.Equal((b, idB, "Tenant warehouse", versionB, both.Id, both.Id),
                (rows.GetGuid(0), rows.GetGuid(1), rows.GetString(2), rows.GetGuid(3), rows.GetInt32(4), rows.GetInt32(5)));
            Assert.True(await rows.ReadAsync(Cancellation));
            Assert.Equal((a, idA, "Updated A", newVersion, both.Id, both.Id),
                (rows.GetGuid(0), rows.GetGuid(1), rows.GetString(2), rows.GetGuid(3), rows.GetInt32(4), rows.GetInt32(5)));
            Assert.False(await rows.ReadAsync(Cancellation));
        }
        await Sql(sql, """
            CREATE TABLE dbo.TenantWarehouseChildProof (
                TenantId uniqueidentifier NOT NULL, WarehouseId uniqueidentifier NOT NULL,
                FOREIGN KEY (TenantId, WarehouseId) REFERENCES dbo.Warehouses (TenantId, WarehouseId));
            """);
        var wrongParent = await Assert.ThrowsAsync<SqlException>(() => Sql(sql,
            "INSERT dbo.TenantWarehouseChildProof VALUES (@tenant, @warehouse);", new("@tenant", a), new("@warehouse", idB)));
        Assert.Equal(547, wrongParent.Number);
        var nullTenant = await Assert.ThrowsAsync<SqlException>(() => Sql(sql,
            "INSERT dbo.Warehouses (WarehouseId, Code, Name) VALUES (NEWID(), 'NULL-TENANT', N'Invalid');"));
        Assert.Equal(515, nullTenant.Number);
        var tenantChange = await Assert.ThrowsAsync<SqlException>(() => Sql(sql,
            "UPDATE dbo.Warehouses SET TenantId = @tenant, Code = 'MOVE-B' WHERE WarehouseId = @id;",
            new("@tenant", a), new("@id", idB)));
        Assert.Equal(51132, tenantChange.Number);
        using var deleted = await PostWarehouse(api, sessionA.Access, "Delete", new { EntityId = idA, Version = newVersion });
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        RecordReceipt("warehouse-cutover", "http-sql", new { TenantA = a, TenantB = b, WarehouseA = idA, WarehouseB = idB,
            Before = (int)before.StatusCode, ReadinessMismatch = (int)readinessMismatch.StatusCode,
            Duplicate = (int)duplicate.StatusCode, CrossUpdate = (int)crossUpdate.StatusCode,
            CrossDelete = (int)crossDelete.StatusCode, NullTenant = nullTenant.Number, WrongParent = wrongParent.Number,
            TenantChange = tenantChange.Number, ConcurrentUpdates = racingUpdates.Select(response => (int)response.StatusCode).ToArray() });
    }

    private static async Task<(Guid Id, Guid Version)> ReadWarehouseWrite(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await ReadJson(response);
        return (json.RootElement.GetProperty("EntityId").GetGuid(), json.RootElement.GetProperty("Version").GetGuid());
    }
}
