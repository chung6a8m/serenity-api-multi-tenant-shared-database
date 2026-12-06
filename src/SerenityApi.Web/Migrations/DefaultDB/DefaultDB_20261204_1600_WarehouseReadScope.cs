using FluentMigrator;
using System.Data;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261204_1600)]
public sealed class DefaultDB_20261204_1600_WarehouseReadScope : Migration
{
    public override void Up()
    {
        Alter.Table("Warehouses").AddColumn("ReadOwnerUserId").AsInt32().Nullable();
        // Deactivate an owner to revoke credentials while keeping their warehouse private.
        // NULL makes a warehouse shared, so owner deletion must be restricted.
        Create.ForeignKey("FK_Warehouses_ReadOwnerUserId_Users")
            .FromTable("Warehouses").ForeignColumn("ReadOwnerUserId")
            .ToTable("Users").PrimaryColumn("UserId")
            .OnDelete(Rule.None);
        Create.Index("IX_Warehouses_ReadOwnerUserId_Name_WarehouseId").OnTable("Warehouses")
            .OnColumn("ReadOwnerUserId").Ascending()
            .OnColumn("Name").Ascending()
            .OnColumn("WarehouseId").Ascending();
    }

    public override void Down() => throw new NotSupportedException(
        "Removing warehouse read scope can expose records owned by another user.");
}
