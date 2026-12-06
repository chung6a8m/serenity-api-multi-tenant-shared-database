using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[FluentMigrator.Tags(Tag), MigrationKey(20261206_1500)]
public sealed class DefaultDB_20261206_1500_WarehouseTenantCutover : Migration
{
    internal const string Tag = "WarehouseTenantCutover";
    internal const long Version = 20261206150000;

    public override void Up()
    {
        Execute.Sql("""
            IF DATABASEPROPERTYEX(DB_NAME(), N'UserAccess') <> N'RESTRICTED_USER'
                THROW 51130, 'Warehouse cutover requires a quiesced database in RESTRICTED_USER.', 1;

            IF EXISTS (SELECT 1 FROM dbo.Warehouses WITH (TABLOCKX, HOLDLOCK) WHERE TenantId IS NULL)
                THROW 51131, 'Warehouse cutover requires an approved backfill of every Warehouse row.', 1;

            ALTER TABLE dbo.Warehouses ALTER COLUMN TenantId uniqueidentifier NOT NULL;
            ALTER TABLE dbo.Warehouses WITH CHECK ADD CONSTRAINT FK_Warehouses_Tenants
                FOREIGN KEY (TenantId) REFERENCES dbo.Tenants (TenantId);
            ALTER TABLE dbo.Warehouses ADD CONSTRAINT UQ_Warehouses_TenantId_WarehouseId UNIQUE (TenantId, WarehouseId);
            CREATE UNIQUE INDEX UQ_Warehouses_TenantId_Code ON dbo.Warehouses (TenantId, Code);
            DROP INDEX UQ_Warehouses_Code ON dbo.Warehouses;
            """);

        Execute.Sql("""
            CREATE TRIGGER dbo.TR_Warehouses_TenantImmutable ON dbo.Warehouses AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF UPDATE(TenantId)
                    THROW 51132, 'Warehouse tenant is immutable.', 1;
            END;
            """);
    }

    public override void Down() => throw new NotSupportedException(
        "Restore the approved pre-cutover backup to reverse Warehouse tenant cutover.");
}
