using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261204_1430)]
public sealed class DefaultDB_20261204_1430_PermissionGeneration : Migration
{
    private static readonly string[] PermissionTables = ["UserPermissions", "UserRoles", "RolePermissions", "Roles"];

    public override void Up()
    {
        Execute.Sql("""
            CREATE TABLE dbo.PermissionGeneration
            (
                Id int NOT NULL PRIMARY KEY CHECK (Id = 1),
                Generation bigint NOT NULL
            );
            INSERT dbo.PermissionGeneration (Id, Generation) VALUES (1, 0);
            """);

        foreach (var table in PermissionTables)
        {
            // Including Roles covers renames, because Serenity resolves assignments by role name.
            Execute.Sql($"""
                CREATE TRIGGER dbo.TR_{table}_PermissionGeneration ON dbo.{table}
                AFTER INSERT, UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted)
                        RETURN;

                    UPDATE dbo.PermissionGeneration SET Generation = Generation + 1 WHERE Id = 1;
                    IF @@ROWCOUNT <> 1
                        THROW 51000, 'Permission generation row is missing.', 1;
                END;
                """);
        }
    }

    public override void Down()
    {
        foreach (var table in PermissionTables)
            Execute.Sql($"DROP TRIGGER dbo.TR_{table}_PermissionGeneration;");

        Delete.Table("PermissionGeneration").InSchema("dbo");
    }
}
