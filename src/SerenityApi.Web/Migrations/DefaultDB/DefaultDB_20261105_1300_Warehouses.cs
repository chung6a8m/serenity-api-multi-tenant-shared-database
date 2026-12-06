using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261105_1300)]
public sealed class DefaultDB_20261105_1300_Warehouses : AutoReversingMigration
{
    public override void Up()
    {
        Create.Table("Warehouses")
            .WithColumn("WarehouseId").AsGuid().PrimaryKey()
            .WithColumn("Code").AsString(32).NotNullable()
            .WithColumn("Name").AsString(256).NotNullable()
            .WithColumn("Note").AsString(1000).Nullable();

        Create.Index("UQ_Warehouses_Code")
            .OnTable("Warehouses")
            .OnColumn("Code").Ascending()
            .WithOptions().Unique();
    }
}
