using Microsoft.Data.SqlClient;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class TenantCatalogSqlTests(ApiFixture fixture, ITestOutputHelper output) : IClassFixture<ApiFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task FreshCatalogSupportsTwoTenantsAndRejectsInvalidRelationships()
    {
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        output.WriteLine($"SQL Server {sql.ServerVersion}. Fresh database created and migrated by ApiFixture.");

        Assert.Equal(0, await Scalar(sql, """
            SELECT (SELECT COUNT(*) FROM dbo.Organizations) + (SELECT COUNT(*) FROM dbo.Tenants)
                + (SELECT COUNT(*) FROM dbo.TenantMemberships);
            """));

        await using (var seed = sql.CreateCommand())
        {
            seed.CommandText = """
                INSERT dbo.Organizations (OrganizationId, Code, Name)
                VALUES ('10000000-0000-4000-8000-000000000001', N'ORG-A', N'Organization A'),
                       ('10000000-0000-4000-8000-000000000002', N'ORG-B', N'Organization B');
                INSERT dbo.Tenants (TenantId, OrganizationId, Code, Name)
                VALUES ('20000000-0000-4000-8000-000000000001', '10000000-0000-4000-8000-000000000001', N'OPERATIONS', N'Tenant A'),
                       ('20000000-0000-4000-8000-000000000002', '10000000-0000-4000-8000-000000000002', N'OPERATIONS', N'Tenant B');

                INSERT dbo.Users (Username, NormalizedUsername, DisplayName, Source, PasswordHash,
                    PasswordSalt, InsertDate, InsertUserId, IsActive)
                VALUES (N'catalog-a', N'CATALOG-A', N'User A', N'site', N'', N'unassigned', SYSUTCDATETIME(), 1, 0),
                       (N'catalog-b', N'CATALOG-B', N'User B', N'site', N'', N'unassigned', SYSUTCDATETIME(), 1, 0),
                       (N'catalog-ab', N'CATALOG-AB', N'User A+B', N'site', N'', N'unassigned', SYSUTCDATETIME(), 1, 0);

                INSERT dbo.TenantMemberships (TenantId, UserId)
                SELECT t.TenantId, u.UserId
                FROM dbo.Tenants t CROSS JOIN dbo.Users u
                WHERE (t.Name = N'Tenant A' AND u.Username IN (N'catalog-a', N'catalog-ab'))
                   OR (t.Name = N'Tenant B' AND u.Username IN (N'catalog-b', N'catalog-ab'));
                """;
            await seed.ExecuteNonQueryAsync(Cancellation);

            Assert.Equal(8, await Scalar(sql, """
                SELECT (SELECT COUNT(*) FROM dbo.Organizations WHERE IsActive = 0)
                    + (SELECT COUNT(*) FROM dbo.Tenants WHERE IsActive = 0)
                    + (SELECT COUNT(*) FROM dbo.TenantMemberships WHERE IsActive = 0);
                """));
            Assert.Equal(6, await Scalar(sql, """
                SELECT (SELECT COUNT(*) FROM dbo.Tenants WHERE SecurityRevision = 0)
                    + (SELECT COUNT(*) FROM dbo.TenantMemberships WHERE SecurityRevision = 0);
                """));

            seed.CommandText = """
                UPDATE dbo.Organizations SET IsActive = 1;
                UPDATE dbo.Tenants SET IsActive = 1;
                UPDATE dbo.TenantMemberships SET IsActive = 1;
                """;
            await seed.ExecuteNonQueryAsync(Cancellation);
        }

        await Reject(sql, 2627, "UQ_Organizations_Code", """
            INSERT dbo.Organizations (OrganizationId, Code, Name) VALUES (NEWID(), N'ORG-A', N'Duplicate');
            """);
        await Reject(sql, 2627, "UQ_Tenants_OrganizationId_Code", """
            INSERT dbo.Tenants (TenantId, OrganizationId, Code, Name)
            VALUES (NEWID(), '10000000-0000-4000-8000-000000000001', N'OPERATIONS', N'Duplicate');
            """);
        await Reject(sql, 2627, "PK_Tenants", """
            INSERT dbo.Tenants (TenantId, OrganizationId, Code, Name)
            VALUES ('20000000-0000-4000-8000-000000000001', '10000000-0000-4000-8000-000000000002', N'OTHER', N'Duplicate ID');
            """);
        await Reject(sql, 547, "FK_Tenants_Organizations", """
            INSERT dbo.Tenants (TenantId, OrganizationId, Code, Name) VALUES (NEWID(), NEWID(), N'ORPHAN', N'Orphan');
            """);
        await Reject(sql, 2627, "PK_TenantMemberships", """
            INSERT dbo.TenantMemberships (TenantId, UserId)
            SELECT '20000000-0000-4000-8000-000000000001', UserId FROM dbo.Users WHERE Username = N'catalog-a';
            """);
        await Reject(sql, 547, "FK_TenantMemberships_Tenants", """
            INSERT dbo.TenantMemberships (TenantId, UserId)
            SELECT NEWID(), UserId FROM dbo.Users WHERE Username = N'catalog-a';
            """);
        await Reject(sql, 547, "FK_TenantMemberships_Users", """
            INSERT dbo.TenantMemberships (TenantId, UserId)
            VALUES ('20000000-0000-4000-8000-000000000001', -1);
            """);
        await Reject(sql, 547, "CK_Tenants_SecurityRevision", "UPDATE dbo.Tenants SET SecurityRevision = -1;");
        await Reject(sql, 547, "CK_TenantMemberships_SecurityRevision", "UPDATE dbo.TenantMemberships SET SecurityRevision = -1;");
        await Reject(sql, 547, "FK_Tenants_Organizations", "DELETE dbo.Organizations WHERE Code = N'ORG-A';");
        await Reject(sql, 547, "FK_TenantMemberships_Tenants", "DELETE dbo.Tenants WHERE Name = N'Tenant A';");
        await Reject(sql, 547, "FK_TenantMemberships_Users", "DELETE dbo.Users WHERE Username = N'catalog-a';");

        await fixture.RestartAsync(Cancellation);
        using var query = sql.CreateCommand();
        query.CommandText = """
            SELECT o.Code, t.Name, u.Username
            FROM dbo.TenantMemberships m
            JOIN dbo.Tenants t ON t.TenantId = m.TenantId
            JOIN dbo.Organizations o ON o.OrganizationId = t.OrganizationId
            JOIN dbo.Users u ON u.UserId = m.UserId
            WHERE o.IsActive = 1 AND t.IsActive = 1 AND m.IsActive = 1
                AND t.SecurityRevision = 1 AND m.SecurityRevision = 1
                AND o.InsertDate <= SYSUTCDATETIME() AND t.InsertDate <= SYSUTCDATETIME()
                AND m.InsertDate <= SYSUTCDATETIME()
            ORDER BY o.Code, u.Username;
            """;
        var memberships = new List<(string Organization, string Tenant, string Username)>();
        await using (var rows = await query.ExecuteReaderAsync(Cancellation))
            while (await rows.ReadAsync(Cancellation))
                memberships.Add((rows.GetString(0), rows.GetString(1), rows.GetString(2)));

        Assert.Equal(new[] { ("ORG-A", "Tenant A", "catalog-a"), ("ORG-A", "Tenant A", "catalog-ab"),
            ("ORG-B", "Tenant B", "catalog-ab"), ("ORG-B", "Tenant B", "catalog-b") }, memberships);
        Assert.Equal(4, await Scalar(sql, "SELECT COUNT(*) FROM dbo.TenantMemberships;"));
        output.WriteLine("Fresh catalog was empty. Both tenants and all four expected memberships persisted after host restart.");
    }

    private async Task Reject(SqlConnection sql, int number, string constraint, string statement)
    {
        using var command = sql.CreateCommand();
        command.CommandText = statement;
        var error = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteNonQueryAsync(Cancellation));
        Assert.Equal(number, error.Number);
        Assert.Contains(constraint, error.Message, StringComparison.Ordinal);
        output.WriteLine($"SQL rejected the operation with {error.Number} ({constraint}).");
    }

    private static async Task<int> Scalar(SqlConnection sql, string statement)
    {
        using var command = sql.CreateCommand();
        command.CommandText = statement;
        return Assert.IsType<int>(await command.ExecuteScalarAsync(Cancellation));
    }
}
