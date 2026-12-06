using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261206_1300)]
public sealed class DefaultDB_20261206_1300_WarehouseTenantPreparation : Migration
{
    public override void Up() => Alter.Table("Warehouses").InSchema("dbo")
        .AddColumn("TenantId").AsGuid().Nullable();

    public override void Down() => throw new NotSupportedException(
        "Application rollback retains the Warehouse tenant column and any approved assignments.");
}
