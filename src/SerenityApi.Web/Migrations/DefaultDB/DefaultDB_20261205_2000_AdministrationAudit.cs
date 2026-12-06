using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261205_2000)]
public sealed class DefaultDB_20261205_2000_AdministrationAudit : Migration
{
    public override void Up() =>
        Execute.Sql("""
            CREATE TABLE dbo.AdministrationAudit (
                AuditId bigint IDENTITY PRIMARY KEY,
                ActorUserId int NOT NULL,
                TargetId int NOT NULL,
                Operation nvarchar(60) NOT NULL,
                ChangedFields nvarchar(500) NOT NULL,
                CorrelationId nvarchar(128) NOT NULL,
                CommittedAt datetimeoffset NOT NULL DEFAULT SYSUTCDATETIME()
            );
            """);

    public override void Down() =>
        throw new NotSupportedException("Committed administration audit records are retained during rollback.");
}
