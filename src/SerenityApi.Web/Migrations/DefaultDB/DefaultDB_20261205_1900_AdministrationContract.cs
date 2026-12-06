using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261205_1900)]
public sealed class DefaultDB_20261205_1900_AdministrationContract : Migration
{
    public override void Up()
    {
        Execute.Sql("""
            IF EXISTS (
                SELECT 1 FROM dbo.Roles GROUP BY TRIM(RoleName) COLLATE Latin1_General_100_CI_AS HAVING COUNT(*) > 1
            )
                THROW 51020, 'Resolve duplicate role names before enabling administration.', 1;

            ALTER TABLE dbo.Users ADD Version uniqueidentifier NOT NULL
                CONSTRAINT DF_Users_Version DEFAULT NEWID();
            ALTER TABLE dbo.Roles ADD Version uniqueidentifier NOT NULL
                CONSTRAINT DF_Roles_Version DEFAULT NEWID();

            ALTER TABLE dbo.Roles ADD RoleNameKey AS (TRIM(RoleName) COLLATE Latin1_General_100_CI_AS) PERSISTED;
            CREATE UNIQUE INDEX UQ_Roles_RoleNameKey ON dbo.Roles(RoleNameKey);
            """);

        Execute.Sql("""
            CREATE TRIGGER dbo.TR_Users_AdministrationVersion ON dbo.Users AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT (UPDATE(Username) OR UPDATE(DisplayName) OR UPDATE(Email) OR UPDATE(IsActive)
                     OR UPDATE(PasswordHash) OR UPDATE(PasswordSalt) OR UPDATE(Source)) RETURN;
                UPDATE target SET Version = NEWID()
                    FROM dbo.Users target INNER JOIN inserted source ON target.UserId = source.UserId;
            END;
            """);
        Execute.Sql("""
            CREATE TRIGGER dbo.TR_Roles_AdministrationVersion ON dbo.Roles AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT UPDATE(RoleName) RETURN;
                UPDATE target SET Version = NEWID()
                    FROM dbo.Roles target INNER JOIN inserted source ON target.RoleId = source.RoleId;
            END;
            """);

        Execute.Sql("""
            ALTER TRIGGER dbo.TR_Roles_PermissionGeneration ON dbo.Roles AFTER INSERT, UPDATE, DELETE AS
            BEGIN
                SET NOCOUNT ON;
                IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted) RETURN;
                IF UPDATE(Version) AND NOT UPDATE(RoleName)
                    AND EXISTS (SELECT 1 FROM inserted) AND EXISTS (SELECT 1 FROM deleted) RETURN;

                UPDATE dbo.PermissionGeneration SET Generation = Generation + 1 WHERE Id = 1;
                IF @@ROWCOUNT <> 1
                    THROW 51000, 'Permission generation row is missing.', 1;
            END;
            """);

        AddAssociationTrigger("UserRoles", "Users", "UserId");
        AddAssociationTrigger("UserPermissions", "Users", "UserId");
        AddAssociationTrigger("RolePermissions", "Roles", "RoleId");
    }

    private void AddAssociationTrigger(string table, string ownerTable, string ownerKey) =>
        Execute.Sql($"""
            CREATE TRIGGER dbo.TR_{table}_AdministrationVersion ON dbo.{table}
            AFTER INSERT, UPDATE, DELETE AS
            BEGIN
                SET NOCOUNT ON;
                UPDATE target SET Version = NEWID()
                    FROM dbo.{ownerTable} target
                    INNER JOIN (SELECT {ownerKey} FROM inserted UNION SELECT {ownerKey} FROM deleted) changed
                    ON target.{ownerKey} = changed.{ownerKey};
            END;
            """);

    public override void Down() =>
        throw new NotSupportedException("Administration versions are retained for optimistic concurrency across rollback.");
}
