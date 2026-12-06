using Microsoft.Data.SqlClient;
using SerenityApi.Initialization;
using System.Net;
using System.Text.Json;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationPermissionAuditUpgradeTests(PrePermissionAuditFixture fixture, ITestOutputHelper output)
    : IClassFixture<PrePermissionAuditFixture>
{
    [Fact]
    public async Task MigrationPreservesOldRecordsAndRestoresWriteReadiness()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(cancellation);
        using var query = sql.CreateCommand();
        query.CommandText = """
            INSERT dbo.AdministrationAudit (ActorUserId, TargetId, Operation, ChangedFields, CorrelationId)
            VALUES (1, 2, N'UserPermissionUpdate', N'Permissions', N'audit-upgrade-original');
            SELECT CONVERT(bigint, SCOPE_IDENTITY());
            """;
        var originalId = Assert.IsType<long>(await query.ExecuteScalarAsync(cancellation));
        query.CommandText = "SELECT CommittedAt FROM dbo.AdministrationAudit WHERE AuditId = @id;";
        query.Parameters.AddWithValue("@id", originalId);
        var committedAt = Assert.IsType<DateTimeOffset>(await query.ExecuteScalarAsync(cancellation));

        using var client = fixture.CreateClient();
        using var before = await client.GetAsync("/health/ready", cancellation);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, before.StatusCode);

        BootstrapMigrations.Apply(fixture.Host.Services);

        using var after = await client.GetAsync("/health/ready", cancellation);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        query.CommandText = """
            SELECT ActorUserId, TargetId, Operation, ChangedFields, CorrelationId, CommittedAt, PermissionDelta
            FROM dbo.AdministrationAudit WHERE AuditId = @id;
            """;
        using (var original = await query.ExecuteReaderAsync(cancellation))
        {
            Assert.True(await original.ReadAsync(cancellation));
            Assert.Equal(1, original.GetInt32(0));
            Assert.Equal(2, original.GetInt32(1));
            Assert.Equal("UserPermissionUpdate", original.GetString(2));
            Assert.Equal("Permissions", original.GetString(3));
            Assert.Equal("audit-upgrade-original", original.GetString(4));
            Assert.Equal(committedAt, original.GetDateTimeOffset(5));
            Assert.True(original.IsDBNull(6));
        }

        query.CommandText = """
            INSERT dbo.AdministrationAudit (ActorUserId, TargetId, Operation, ChangedFields, CorrelationId)
            VALUES (1, 2, N'UserUpdate', N'DisplayName', N'audit-upgrade-old-writer');
            SELECT PermissionDelta FROM dbo.AdministrationAudit WHERE AuditId = SCOPE_IDENTITY();
            """;
        Assert.Equal(DBNull.Value, await query.ExecuteScalarAsync(cancellation));
        output.WriteLine(JsonSerializer.Serialize(new
        {
            ReadinessBefore = (int)before.StatusCode, ReadinessAfter = (int)after.StatusCode,
            OriginalRowPreserved = true, OriginalPermissionDelta = (string?)null, OldWriterCompatible = true
        }));
    }
}

public sealed class PrePermissionAuditFixture : AuthenticationFixture
{
    protected override long? BusinessMigrationVersion => 20261205200000;
}
