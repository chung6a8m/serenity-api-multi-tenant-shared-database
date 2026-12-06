using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261204_1400)]
public sealed class DefaultDB_20261204_1400_PasswordHashLength(IOptions<UserEntityOptions>? userEntityOptions = null)
    : Migration
{
    public override void Up() => Alter.Column("PasswordHash")
        .OnTable(userEntityOptions?.Value?.TableName ?? "Users").AsString(256).NotNullable();

    public override void Down()
    {
        // Keep the expanded column so rolling back does not truncate converted hashes.
    }
}
