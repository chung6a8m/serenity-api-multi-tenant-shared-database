using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261206_1400)]
public sealed class DefaultDB_20261206_1400_TenantAuthority : Migration
{
    public override void Up()
    {
        Alter.Table("TenantMemberships").InSchema("dbo")
            .AddColumn("MembershipStamp").AsGuid().NotNullable().WithDefault(SystemMethods.NewGuid);

        Execute.Sql("""
            CREATE TRIGGER dbo.TR_Tenants_AuthorityRevision ON dbo.Tenants
            AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF UPDATE(TenantId)
                    THROW 51120, 'Tenant identity is immutable.', 1;
                IF EXISTS (
                    SELECT 1 FROM inserted i JOIN deleted d ON d.TenantId = i.TenantId
                    WHERE i.SecurityRevision < d.SecurityRevision
                )
                    THROW 51121, 'Tenant security revision cannot decrease.', 1;

                IF UPDATE(IsActive)
                    UPDATE t SET SecurityRevision = t.SecurityRevision + 1
                    FROM dbo.Tenants t JOIN inserted i ON i.TenantId = t.TenantId
                    JOIN deleted d ON d.TenantId = i.TenantId
                    WHERE i.IsActive <> d.IsActive AND i.SecurityRevision = d.SecurityRevision;
            END;
            """);
        Execute.Sql("""
            CREATE TRIGGER dbo.TR_TenantMemberships_AuthorityRevision ON dbo.TenantMemberships
            AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF UPDATE(TenantId) OR UPDATE(UserId) OR UPDATE(MembershipStamp)
                    THROW 51122, 'Membership identity is immutable.', 1;
                IF EXISTS (
                    SELECT 1 FROM inserted i JOIN deleted d ON d.TenantId = i.TenantId AND d.UserId = i.UserId
                    WHERE i.SecurityRevision < d.SecurityRevision
                )
                    THROW 51123, 'Membership security revision cannot decrease.', 1;

                IF UPDATE(IsActive)
                    UPDATE m SET SecurityRevision = m.SecurityRevision + 1
                    FROM dbo.TenantMemberships m JOIN inserted i ON i.TenantId = m.TenantId AND i.UserId = m.UserId
                    JOIN deleted d ON d.TenantId = i.TenantId AND d.UserId = i.UserId
                    WHERE i.IsActive <> d.IsActive AND i.SecurityRevision = d.SecurityRevision;
            END;
            """);
    }

    public override void Down() => throw new NotSupportedException(
        "Membership identities and security revisions must be retained during rollback.");
}
