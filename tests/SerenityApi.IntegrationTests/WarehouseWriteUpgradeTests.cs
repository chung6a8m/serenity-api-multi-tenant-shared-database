using Microsoft.Data.SqlClient;
using SerenityApi.Initialization;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class WarehouseWriteUpgradeTests(PreWarehouseWritesFixture fixture)
    : IClassFixture<PreWarehouseWritesFixture>
{
    [Fact]
    public async Task ForwardMigrationPreservesOwnershipAndBackfillsDistinctVersions()
    {
        var owner = await AuthenticationProofTests.CreateUser(fixture, "warehouse-write-upgrade", allowRead: true);
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COL_LENGTH('dbo.Warehouses', 'Version');
            """;
        Assert.Equal(DBNull.Value, await command.ExecuteScalarAsync(cancellationToken));

        command.CommandText = """
            INSERT INTO dbo.Warehouses (WarehouseId, Code, Name, Note, ReadOwnerUserId)
            VALUES (NEWID(), 'WH-UPGRADE-1', 'Shared Warehouse', NULL, NULL),
                   (NEWID(), 'WH-UPGRADE-2', 'Private Warehouse', 'Preserved', @owner);
            """;
        command.Parameters.AddWithValue("@owner", owner.Id);
        Assert.Equal(2, await command.ExecuteNonQueryAsync(cancellationToken));

        BootstrapMigrations.Apply(fixture.Host.Services);
        command.CommandText = """
            SELECT ReadOwnerUserId, Note, IsActive, Version,
                   CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId
            FROM dbo.Warehouses
            WHERE Code IN ('WH-UPGRADE-1', 'WH-UPGRADE-2') ORDER BY Code;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        Assert.True(reader.IsDBNull(0));
        Assert.True(reader.IsDBNull(1));
        var first = AssertBackfill(reader);

        Assert.True(await reader.ReadAsync(cancellationToken));
        Assert.Equal(owner.Id, reader.GetInt32(0));
        Assert.Equal("Preserved", reader.GetString(1));
        Assert.NotEqual(first, AssertBackfill(reader));
        Assert.False(await reader.ReadAsync(cancellationToken));
    }

    private static Guid AssertBackfill(SqlDataReader reader)
    {
        Assert.True(reader.GetBoolean(2));
        var version = reader.GetGuid(3);
        Assert.NotEqual(Guid.Empty, version);
        for (var column = 4; column <= 7; column++)
            Assert.True(reader.IsDBNull(column));
        return version;
    }
}

public sealed class PreWarehouseWritesFixture : ApiFixture
{
    protected override bool EnableAuthentication => true;
    protected override long? BusinessMigrationVersion => 20261204160000;
}
