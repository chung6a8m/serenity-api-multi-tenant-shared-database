using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261206_1600)]
public sealed class DefaultDB_20261206_1600_TenantPermissions : Migration
{
    public override void Up() => Execute.Sql("""
        ALTER TABLE dbo.Tenants ADD PermissionRevision bigint NOT NULL CONSTRAINT DF_Tenants_PermissionRevision DEFAULT (0),
            CONSTRAINT CK_Tenants_PermissionRevision CHECK (PermissionRevision >= 0);

        CREATE TABLE dbo.TenantRoles (
            TenantId uniqueidentifier NOT NULL, RoleId uniqueidentifier NOT NULL,
            RoleName nvarchar(100) NOT NULL, NormalizedRoleName nvarchar(100) NOT NULL,
            CONSTRAINT PK_TenantRoles PRIMARY KEY (TenantId, RoleId),
            CONSTRAINT UQ_TenantRoles_Name UNIQUE (TenantId, NormalizedRoleName),
            CONSTRAINT FK_TenantRoles_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants (TenantId)
        );

        CREATE TABLE dbo.TenantRolePermissions (
            TenantId uniqueidentifier NOT NULL, RoleId uniqueidentifier NOT NULL, PermissionKey nvarchar(100) NOT NULL,
            CONSTRAINT PK_TenantRolePermissions PRIMARY KEY (TenantId, RoleId, PermissionKey),
            CONSTRAINT FK_TenantRolePermissions_TenantRoles FOREIGN KEY (TenantId, RoleId) REFERENCES dbo.TenantRoles (TenantId, RoleId),
            CONSTRAINT CK_TenantRolePermissions_PermissionKey CHECK (PermissionKey IN
                (N'Warehouse:Read', N'Warehouse:Create', N'Warehouse:Update', N'Warehouse:Delete'))
        );

        CREATE TABLE dbo.TenantUserRoles (
            TenantId uniqueidentifier NOT NULL, UserId int NOT NULL, RoleId uniqueidentifier NOT NULL,
            CONSTRAINT PK_TenantUserRoles PRIMARY KEY (TenantId, UserId, RoleId),
            CONSTRAINT FK_TenantUserRoles_Membership FOREIGN KEY (TenantId, UserId) REFERENCES dbo.TenantMemberships (TenantId, UserId),
            CONSTRAINT FK_TenantUserRoles_Role FOREIGN KEY (TenantId, RoleId) REFERENCES dbo.TenantRoles (TenantId, RoleId)
        );
        CREATE INDEX IX_TenantUserRoles_Role ON dbo.TenantUserRoles (TenantId, RoleId, UserId);

        CREATE TABLE dbo.TenantUserPermissions (
            TenantId uniqueidentifier NOT NULL, UserId int NOT NULL, PermissionKey nvarchar(100) NOT NULL, Granted bit NOT NULL,
            CONSTRAINT PK_TenantUserPermissions PRIMARY KEY (TenantId, UserId, PermissionKey),
            CONSTRAINT FK_TenantUserPermissions_Membership FOREIGN KEY (TenantId, UserId) REFERENCES dbo.TenantMemberships (TenantId, UserId),
            CONSTRAINT CK_TenantUserPermissions_PermissionKey CHECK (PermissionKey IN
                (N'Tenant:Admin', N'Warehouse:Read', N'Warehouse:Create', N'Warehouse:Update', N'Warehouse:Delete'))
        );

        CREATE TABLE dbo.TenantAdministrationAudit (
            AuditId bigint IDENTITY NOT NULL PRIMARY KEY, TenantId uniqueidentifier NOT NULL, ActorUserId int NOT NULL,
            TargetUserId int NULL, TargetRoleId uniqueidentifier NULL, Operation nvarchar(64) NOT NULL,
            OccurredAtUtc datetime2 NOT NULL CONSTRAINT DF_TenantAdministrationAudit_OccurredAtUtc DEFAULT SYSUTCDATETIME(),
            CONSTRAINT FK_TenantAdministrationAudit_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants (TenantId)
        );
        """);

    public override void Down() => throw new NotSupportedException("Tenant permission data must be retained during rollback.");
}
