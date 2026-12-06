using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261205_2100)]
public sealed class DefaultDB_20261205_2100_AdministrationPermissionAudit : Migration
{
    public override void Up()
    {
        Execute.Sql("ALTER TABLE dbo.AdministrationAudit ADD PermissionDelta nvarchar(max) NULL;");
        // Two full sets of 1,000 100-character keys fit with six JSON characters per UTF-16 code unit.
        Execute.Sql("""
            ALTER TABLE dbo.AdministrationAudit ADD CONSTRAINT CK_AdministrationAudit_PermissionDelta CHECK (
                PermissionDelta IS NULL OR (ISJSON(PermissionDelta) = 1 AND LEFT(PermissionDelta, 1) = N'['
                    AND DATALENGTH(PermissionDelta) <= 2700000)
            );
            """);
    }

    public override void Down() =>
        throw new NotSupportedException("Committed permission audit details are retained during rollback.");
}
