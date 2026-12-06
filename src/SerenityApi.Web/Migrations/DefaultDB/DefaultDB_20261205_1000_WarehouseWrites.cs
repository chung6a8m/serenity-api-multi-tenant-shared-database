using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261205_1000)]
public sealed class DefaultDB_20261205_1000_WarehouseWrites : Migration
{
    public override void Up()
    {
        Alter.Table("Warehouses")
            .AddColumn("IsActive").AsBoolean().NotNullable().WithDefaultValue(true)
            .AddColumn("Version").AsGuid().NotNullable().WithDefault(SystemMethods.NewGuid)
            .AddColumn("CreatedAtUtc").AsDateTime2().Nullable()
            .AddColumn("CreatedByUserId").AsInt32().Nullable()
            .AddColumn("UpdatedAtUtc").AsDateTime2().Nullable()
            .AddColumn("UpdatedByUserId").AsInt32().Nullable();
    }

    public override void Down() => throw new NotSupportedException(
        "Removing warehouse versions and audit data discards write history.");
}
