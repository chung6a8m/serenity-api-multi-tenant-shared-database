using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[FluentMigrator.Tags(DefaultDB_20261206_1500_WarehouseTenantCutover.Tag), MigrationKey(20261206_1700)]
public sealed class DefaultDB_20261206_1700_WarehouseTenantLookupIndex : Migration
{
    internal const long Version = 20261206170000;

    public override void Up() => Execute.Sql("""
        IF DATABASEPROPERTYEX(DB_NAME(), N'UserAccess') <> N'RESTRICTED_USER'
            THROW 51133, 'Warehouse tenant index installation requires the cutover maintenance window.', 1;

        CREATE INDEX IX_Warehouses_Tenant_Name ON dbo.Warehouses (TenantId, Name, WarehouseId)
            INCLUDE (ReadOwnerUserId, Code);
        """);

    public override void Down() => Delete.Index("IX_Warehouses_Tenant_Name").OnTable("Warehouses").InSchema("dbo");
}
