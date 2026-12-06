using System.Data;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using SerenityApi.Initialization;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class WarehouseTenantPreparationTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UpgradeAndOfflineBackfillPreserveLegacyWritesAndWarehouseData()
    {
        await using var fixture = new PreWarehouseTenantFixture();
        await fixture.InitializeAsync();
        var user = await AuthenticationProofTests.CreateUser(fixture, "warehouse-tenant-prep", allowRead: true);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        await using var master = new SqlConnection(new SqlConnectionStringBuilder(fixture.ConnectionString)
        {
            InitialCatalog = "master"
        }.ConnectionString);
        await master.OpenAsync(Cancellation);
        await Execute(sql, """
            INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
            VALUES (@userId, 'Warehouse:Create', 1), (@userId, 'Warehouse:Update', 1);
            """, new SqlParameter("@userId", user.Id));

        using var client = fixture.CreateClient();
        var authorization = AuthenticationProofTests.AuthorizationRequest.Create(scope: "warehouse.read warehouse.write");
        var code = await AuthenticationProofTests.GrantCode(client, user, authorization);
        using var exchange = await AuthenticationProofTests.ExchangeCode(client, code, authorization.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var credentials = await AuthenticationProofTests.ReadJson(exchange);
        client.DefaultRequestHeaders.Authorization = new("Bearer", credentials.RootElement.GetProperty("access_token").GetString());

        var existing = await Write(client, "Create", new { Entity = new { Code = "MTSD-OLD", Name = "Private", Note = "Tiếng Việt" } });
        Assert.Equal(DBNull.Value, await Scalar(sql, "SELECT COL_LENGTH('dbo.Warehouses', 'TenantId');"));
        var beforeUpgrade = await WarehouseSnapshot(sql);

        BootstrapMigrations.Apply(fixture.Host.Services);
        Assert.Equal(1, await Scalar(sql, """
            SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Warehouses')
                AND name = N'TenantId' AND TYPE_NAME(user_type_id) = N'uniqueidentifier'
                AND is_nullable = 1 AND default_object_id = 0;
            """));
        Assert.Equal(beforeUpgrade, await WarehouseSnapshot(sql));
        Assert.Equal(0L, await Scalar(sql, "SELECT COUNT_BIG(*) FROM dbo.Warehouses WHERE TenantId IS NOT NULL;"));
        var newRow = await Write(client, "Create", new { Entity = new { Code = "MTSD-NEW", Name = "New" } });
        var updated = await Write(client, "Update", new
        {
            EntityId = existing.Id,
            existing.Version,
            Entity = new { Name = "Before backfill" }
        });
        Assert.Equal(existing.Id, updated.Id);
        Assert.NotEqual(existing.Version, updated.Version);
        var tenant = Guid.NewGuid();
        var other = Guid.NewGuid();
        await Execute(sql, """
            DECLARE @organization uniqueidentifier = NEWID();
            INSERT dbo.Organizations (OrganizationId, Code, Name) VALUES (@organization, 'TEST', 'Synthetic');
            INSERT dbo.Tenants (TenantId, OrganizationId, Code, Name)
            VALUES (@tenant, @organization, 'A', 'Backfill target'), (@other, @organization, 'B', 'Unassigned');
            """, new SqlParameter("@tenant", tenant), new SqlParameter("@other", other));

        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Prepare-WarehouseTenantBackfill.sql"), Cancellation);
        var legacy = await WarehouseSnapshot(sql);
        var preview = await Backfill(sql, script, fixture.DatabaseName, tenant);
        Assert.Equal(legacy, (preview.Count, preview.Hash));
        Assert.Equal(legacy.Count, preview.Pending);
        Assert.Equal(0L, preview.Updated);
        var approval = (preview.Count, Hash: preview.ApprovalHash);
        await Reject(51104, () => Backfill(sql, script, fixture.DatabaseName, tenant, approval), legacy);
        try
        {
            await Execute(sql, "SET XACT_ABORT ON; BEGIN TRANSACTION;");
            await Reject(50000, () => Backfill(sql, script, fixture.DatabaseName, tenant, approval), legacy);
            Assert.Equal((short)1, await Scalar(sql, "SELECT XACT_STATE();"));
        }
        finally
        {
            await Execute(sql, "IF @@TRANCOUNT <> 0 ROLLBACK TRANSACTION;");
        }
        try
        {
            await Execute(sql, "SET IMPLICIT_TRANSACTIONS ON;");
            var error = await Assert.ThrowsAsync<SqlException>(() => Backfill(sql, script, fixture.DatabaseName, tenant, approval));
            Assert.Equal(50000, error.Number);
            Assert.Equal(0, await Scalar(sql, "SELECT @@TRANCOUNT;"));
        }
        finally
        {
            await Execute(sql, "IF @@TRANCOUNT <> 0 ROLLBACK TRANSACTION; SET IMPLICIT_TRANSACTIONS OFF;");
        }

        await sql.CloseAsync();
        await Execute(master, $"ALTER DATABASE [{fixture.DatabaseName}] SET RESTRICTED_USER WITH ROLLBACK IMMEDIATE;");
        await sql.OpenAsync(Cancellation);
        try
        {
            await Reject(51101, () => Backfill(sql, script, "wrong-database", tenant, approval), legacy);
            await Reject(51103, () => Backfill(sql, script, fixture.DatabaseName, Guid.NewGuid(), approval), legacy);
            await Reject(51108, () => Backfill(sql, script, fixture.DatabaseName, other, approval), legacy);
            await Reject(51108, () => Backfill(sql, script, fixture.DatabaseName, tenant, (approval.Count + 1, approval.Hash)), legacy);
            var staleHash = (approval.Hash[0] == '0' ? "1" : "0") + approval.Hash[1..];
            await Reject(51108, () => Backfill(sql, script, fixture.DatabaseName, tenant, (legacy.Count, staleHash)), legacy);

            await Execute(sql, """
                ALTER TABLE dbo.Warehouses NOCHECK CONSTRAINT FK_Warehouses_ReadOwnerUserId_Users;
                UPDATE dbo.Warehouses SET ReadOwnerUserId = -1 WHERE WarehouseId = @id;
                """, new SqlParameter("@id", existing.Id));
            await Reject(51105, () => Backfill(sql, script, fixture.DatabaseName, tenant, approval), await WarehouseSnapshot(sql));
            await Execute(sql, """
                UPDATE dbo.Warehouses SET ReadOwnerUserId = @user WHERE WarehouseId = @id;
                ALTER TABLE dbo.Warehouses WITH CHECK CHECK CONSTRAINT FK_Warehouses_ReadOwnerUserId_Users;
                """, new SqlParameter("@id", existing.Id), new SqlParameter("@user", user.Id));
            Assert.Equal(legacy, await WarehouseSnapshot(sql));
            await SetTenant(Guid.NewGuid());
            await Reject(51106, () => Backfill(sql, script, fixture.DatabaseName, tenant, approval), legacy, mapped: 1);
            await SetTenant(other);
            await Reject(51107, () => Backfill(sql, script, fixture.DatabaseName, tenant, approval), legacy, mapped: 1);
            await SetTenant(null);

            await Execute(sql, """
                CREATE TRIGGER dbo.TR_WarehouseBackfillTest ON dbo.Warehouses AFTER UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    UPDATE w SET Note = N'Unexpected side effect'
                    FROM dbo.Warehouses AS w INNER JOIN inserted AS i ON i.WarehouseId = w.WarehouseId;
                END;
                """);
            await Reject(51110, () => Backfill(sql, script, fixture.DatabaseName, tenant, approval), legacy);
            await Execute(sql, "DROP TRIGGER dbo.TR_WarehouseBackfillTest;");

            var applied = await Backfill(sql, script, fixture.DatabaseName, tenant, approval);
            Assert.Equal(legacy, (applied.Count, applied.Hash));
            Assert.Equal(legacy.Count, applied.Updated);
            Assert.Equal(0L, applied.Pending);
            Assert.Equal(0L, await Scalar(sql, "SELECT COUNT_BIG(*) FROM dbo.Warehouses WHERE TenantId IS NULL OR TenantId <> @tenant;",
                new SqlParameter("@tenant", tenant)));
            var repeated = await Backfill(sql, script, fixture.DatabaseName, tenant, approval);
            Assert.Equal(0L, repeated.Updated);
            Assert.Equal(legacy, await WarehouseSnapshot(sql));
        }
        finally
        {
            await sql.CloseAsync();
            await Execute(master, $"ALTER DATABASE [{fixture.DatabaseName}] SET MULTI_USER;", cancellation: CancellationToken.None);
        }

        using var assignedUpdate = await client.PostAsJsonAsync("/api/v1/Warehouse/Update", new
        {
            EntityId = updated.Id,
            updated.Version,
            Entity = new { Name = "After backfill" }
        }, JsonSerializerOptions.Default, Cancellation);
        Assert.Equal(HttpStatusCode.NotFound, assignedUpdate.StatusCode);
        using var duplicate = await client.PostAsJsonAsync("/api/v1/Warehouse/Create",
            new { Entity = new { Code = "MTSD-OLD", Name = "Duplicate" } }, JsonSerializerOptions.Default, Cancellation);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var after = await Write(client, "Create", new { Entity = new { Code = "MTSD-LATE", Name = "After backfill" } });
        await sql.OpenAsync(Cancellation);
        Assert.Equal(tenant, await Scalar(sql, "SELECT TenantId FROM dbo.Warehouses WHERE WarehouseId = @id;",
            new SqlParameter("@id", updated.Id)));
        Assert.Equal(updated.Version, await Scalar(sql, "SELECT Version FROM dbo.Warehouses WHERE WarehouseId = @id;",
            new SqlParameter("@id", updated.Id)));
        Assert.Equal(tenant, await Scalar(sql, "SELECT TenantId FROM dbo.Warehouses WHERE WarehouseId = @id;",
            new SqlParameter("@id", newRow.Id)));
        Assert.Equal(DBNull.Value, await Scalar(sql, "SELECT TenantId FROM dbo.Warehouses WHERE WarehouseId = @id;",
            new SqlParameter("@id", after.Id)));
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Warehouse rehearsal: count={legacy.Count}, SHA-256={legacy.Hash}, assigned={legacy.Count}, orphan=0, repeat update=0.");

        async Task SetTenant(Guid? value) => await Execute(sql, "UPDATE dbo.Warehouses SET TenantId = @value WHERE WarehouseId = @id;",
            new SqlParameter("@value", SqlDbType.UniqueIdentifier) { Value = (object?)value ?? DBNull.Value },
            new SqlParameter("@id", existing.Id));

        async Task Reject(int expectedError, Func<Task> action, (long Count, string Hash) snapshot, long mapped = 0)
        {
            var error = await Assert.ThrowsAsync<SqlException>(action);
            Assert.Equal(expectedError, error.Number);
            Assert.Equal(snapshot, await WarehouseSnapshot(sql));
            Assert.Equal(mapped, await Scalar(sql, "SELECT COUNT_BIG(*) FROM dbo.Warehouses WHERE TenantId IS NOT NULL;"));
        }
    }

    [Fact(Explicit = true)]
    public async Task PreUpgradeBackupRestoresLegacySchemaAndWarehouseChecksum()
    {
        await using var fixture = new PreWarehouseTenantFixture();
        await fixture.InitializeAsync();
        await using var source = new SqlConnection(fixture.ConnectionString);
        await source.OpenAsync(Cancellation);
        await Execute(source, """
            INSERT dbo.Warehouses (WarehouseId, Code, Name, Note)
            VALUES (NEWID(), 'MTSD-BACKUP', 'Synthetic Warehouse', 'Restore rehearsal');
            """);
        await RehearseRestoreAsync(fixture, source, (_, _) =>
        {
            BootstrapMigrations.Apply(fixture.Host.Services);
            return Task.CompletedTask;
        }, restoredVersion: 20261206120000L, restoredTenantColumn: false);
    }

    [Fact(Explicit = true)]
    public async Task PreCutoverBackupRestoresTenantAssignmentAndNullableSchema()
    {
        await using var fixture = new TenantProofFixture();
        await fixture.InitializeAsync();
        await using var source = new SqlConnection(fixture.ConnectionString);
        await source.OpenAsync(Cancellation);
        await Execute(source, """
            DECLARE @organization uniqueidentifier = NEWID(), @tenant uniqueidentifier = NEWID();
            INSERT dbo.Organizations (OrganizationId, Code, Name) VALUES (@organization, 'CUT', 'Synthetic');
            INSERT dbo.Tenants (TenantId, OrganizationId, Code, Name) VALUES (@tenant, @organization, 'A', 'Restore target');
            INSERT dbo.Warehouses (WarehouseId, TenantId, Code, Name)
            VALUES (NEWID(), @tenant, 'MTSD-CUTOVER-RESTORE', 'Assigned Warehouse');
            UPDATE dbo.Warehouses SET TenantId = @tenant WHERE TenantId IS NULL;
            """);
        await RehearseRestoreAsync(fixture, source, async (master, original) =>
        {
            await Execute(master, $"ALTER DATABASE [{fixture.DatabaseName}] SET RESTRICTED_USER WITH ROLLBACK IMMEDIATE;");
            try
            {
                BootstrapMigrations.ApplyTenantWarehouseCutover(fixture.Host.Services);
            }
            finally
            {
                await Execute(master, $"ALTER DATABASE [{fixture.DatabaseName}] SET MULTI_USER;");
            }
            await original.CloseAsync();
            await original.OpenAsync(Cancellation);
            Assert.Equal(0, await Scalar(original,
                "SELECT COLUMNPROPERTY(OBJECT_ID(N'dbo.Warehouses'), N'TenantId', 'AllowsNull');"));
        }, restoredVersion: null, restoredTenantColumn: true);
    }

    internal static async Task RehearseRestoreAsync(ApiFixture fixture, SqlConnection source,
        Func<SqlConnection, SqlConnection, Task> upgrade, long? restoredVersion, bool restoredTenantColumn,
        Func<SqlConnection, Task>? verifyRestored = null)
    {
        var expected = await WarehouseSnapshot(source);
        const string versionQuery = "SELECT MAX(Version) FROM dbo.VersionInfo;";
        var sourceVersion = Assert.IsType<long>(await Scalar(source, versionQuery));
        if (restoredVersion is { } version)
            Assert.Equal(version, sourceVersion);
        const string tenantQuery = "SELECT COLUMNPROPERTY(OBJECT_ID(N'dbo.Warehouses'), N'TenantId', 'AllowsNull');";
        var expectedTenant = restoredTenantColumn
            ? await Scalar(source, "SELECT TenantId FROM dbo.Warehouses;")
            : null;
        var connections = new SqlConnectionStringBuilder(fixture.ConnectionString) { InitialCatalog = "master" };
        await using var master = new SqlConnection(connections.ConnectionString);
        await master.OpenAsync(Cancellation);
        var target = "Mtsd01bRestore_" + Guid.NewGuid().ToString("N");
        var dataPath = Assert.IsType<string>(await Scalar(master,
            "SELECT CONVERT(nvarchar(4000), SERVERPROPERTY('InstanceDefaultDataPath'));"));
        Assert.True(Directory.Exists(dataPath), "Run this explicit rehearsal on the same host as the synthetic SQL Server.");
        var backup = Path.Join(dataPath, target + ".bak");
        Assert.False(File.Exists(backup));
        Assert.Equal(DBNull.Value, await Scalar(master, "SELECT DB_ID(@name);", new SqlParameter("@name", target)));
        using var files = Command(master, """
            SELECT name, type FROM sys.master_files WHERE database_id = DB_ID(@name) ORDER BY file_id;
            """, new SqlParameter("@name", fixture.DatabaseName));
        var moves = new List<string>();
        await using (var reader = await files.ExecuteReaderAsync(Cancellation))
        {
            while (await reader.ReadAsync(Cancellation))
            {
                var extension = reader.GetByte(1) switch
                {
                    0 => "mdf",
                    1 => "ldf",
                    _ => throw new InvalidOperationException("Expected SQL data and log files.")
                };
                var path = Path.Join(dataPath, $"{target}_{moves.Count}.{extension}");
                moves.Add($"MOVE {SqlLiteral(reader.GetString(0))} TO {SqlLiteral(path)}");
            }
        }
        Assert.Equal(2, moves.Count);
        connections.InitialCatalog = target;
        connections.Pooling = false;
        try
        {
            await Execute(master, $"BACKUP DATABASE [{fixture.DatabaseName}] TO DISK = {SqlLiteral(backup)} WITH COPY_ONLY, CHECKSUM;");
            await Execute(master, $"RESTORE VERIFYONLY FROM DISK = {SqlLiteral(backup)} WITH CHECKSUM;");
            await upgrade(master, source);
            Assert.Equal((short)16, await Scalar(source, "SELECT COL_LENGTH('dbo.Warehouses', 'TenantId');"));

            await Execute(master, $"RESTORE DATABASE [{target}] FROM DISK = {SqlLiteral(backup)} WITH CHECKSUM, {string.Join(", ", moves)};");
            await Execute(master, $"DBCC CHECKDB (N'{target}') WITH NO_INFOMSGS, ALL_ERRORMSGS;");
            await using var restored = new SqlConnection(connections.ConnectionString);
            await restored.OpenAsync(Cancellation);
            Assert.Equal(sourceVersion, await Scalar(restored, versionQuery));
            Assert.Equal(restoredTenantColumn ? (object)1 : DBNull.Value, await Scalar(restored, tenantQuery));
            if (restoredTenantColumn)
                Assert.Equal(expectedTenant, await Scalar(restored, "SELECT TenantId FROM dbo.Warehouses;"));
            Assert.Equal(expected, await WarehouseSnapshot(restored));
            if (verifyRestored is not null)
                await verifyRestored(restored);
            TestContext.Current.TestOutputHelper?.WriteLine(
                $"Backup/restore with CHECKSUM and DBCC CHECKDB: pre-upgrade and restored count={expected.Count}, SHA-256={expected.Hash}.");
        }
        finally
        {
            await Execute(master, $"""
                IF DB_ID(N'{target}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{target}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{target}];
                END;
                """, cancellation: CancellationToken.None);
            File.Delete(backup);
        }
    }

    private static string SqlLiteral(string value) => "N'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    internal static async Task BackfillCutoverFixtureAsync(ApiFixture fixture, SqlConnection sql, Guid tenant)
    {
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Prepare-WarehouseTenantBackfill.sql"), Cancellation);
        var preview = await Backfill(sql, script, fixture.DatabaseName, tenant);
        var applied = await Backfill(sql, script, fixture.DatabaseName, tenant, (preview.Count, preview.ApprovalHash));
        Assert.Equal(preview.Pending, applied.Updated);
        Assert.Equal(0L, applied.Pending);
    }

    private static async Task<(Guid Id, Guid Version)> Write(HttpClient client, string operation, object request)
    {
        using var response = await client.PostAsJsonAsync($"/api/v1/Warehouse/{operation}", request, JsonSerializerOptions.Default, Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await AuthenticationProofTests.ReadJson(response);
        return (body.RootElement.GetProperty("EntityId").GetGuid(), body.RootElement.GetProperty("Version").GetGuid());
    }

    private static async Task<(long Count, string Hash)> WarehouseSnapshot(SqlConnection sql)
    {
        using var command = Command(sql, """
            SELECT COUNT_BIG(*), HASHBYTES('SHA2_256', COALESCE((
                SELECT WarehouseId, Code, Name, Note, ReadOwnerUserId, IsActive, Version,
                    CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId
                FROM dbo.Warehouses ORDER BY WarehouseId FOR JSON PATH, INCLUDE_NULL_VALUES
            ), N'[]')) FROM dbo.Warehouses;
            """);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await reader.ReadAsync(Cancellation));
        return (reader.GetInt64(0), Convert.ToHexString(reader.GetFieldValue<byte[]>(1)));
    }

    private static async Task<(long Count, string Hash, long Pending, long Updated, string ApprovalHash)> Backfill(
        SqlConnection sql, string script, string database, Guid tenant, (long Count, string Hash)? approved = null)
    {
        using var command = Command(sql, script,
            new SqlParameter("@ExpectedDatabase", database),
            new SqlParameter("@ApprovedTenantId", tenant),
            new SqlParameter("@Apply", approved.HasValue),
            new SqlParameter("@ExpectedWarehouseCount", SqlDbType.BigInt) { Value = (object?)approved?.Count ?? DBNull.Value },
            new SqlParameter("@ExpectedApprovalSha256", SqlDbType.VarBinary, 32) { Value = approved is { } receipt ? Convert.FromHexString(receipt.Hash) : DBNull.Value });
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await reader.ReadAsync(Cancellation));
        return (reader.GetInt64(0), Convert.ToHexString(reader.GetFieldValue<byte[]>(1)),
            reader.GetInt64(2), reader.GetInt64(3), Convert.ToHexString(reader.GetFieldValue<byte[]>(4)));
    }

    private static SqlCommand Command(SqlConnection sql, string query, params SqlParameter[] parameters)
    {
        var command = sql.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddRange(parameters);
        return command;
    }

    private static async Task<object?> Scalar(SqlConnection sql, string query, params SqlParameter[] parameters)
    {
        using var command = Command(sql, query, parameters);
        return await command.ExecuteScalarAsync(Cancellation);
    }

    private static async Task Execute(SqlConnection sql, string query, SqlParameter? first = null, SqlParameter? second = null,
        CancellationToken? cancellation = null)
    {
        using var command = sql.CreateCommand();
        command.CommandText = query;
        if (first is not null)
            command.Parameters.Add(first);
        if (second is not null)
            command.Parameters.Add(second);
        await command.ExecuteNonQueryAsync(cancellation ?? Cancellation);
    }
}

public sealed class PreWarehouseTenantFixture : ApiFixture
{
    protected override bool EnableAuthentication => true;
    protected override long? BusinessMigrationVersion => 20261206120000;
}
