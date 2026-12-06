using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261206_1200)]
public sealed class DefaultDB_20261206_1200_TenantCatalog : Migration
{
    public override void Up() => Execute.Sql("""
        CREATE TABLE dbo.Organizations (
            OrganizationId uniqueidentifier NOT NULL,
            Code nvarchar(64) NOT NULL,
            Name nvarchar(200) NOT NULL,
            IsActive bit NOT NULL CONSTRAINT DF_Organizations_IsActive DEFAULT (0),
            InsertDate datetime2 NOT NULL CONSTRAINT DF_Organizations_InsertDate DEFAULT SYSUTCDATETIME(),
            InsertUserId int NULL,
            UpdateDate datetime2 NULL,
            UpdateUserId int NULL,
            CONSTRAINT PK_Organizations PRIMARY KEY (OrganizationId),
            CONSTRAINT UQ_Organizations_Code UNIQUE (Code)
        );

        CREATE TABLE dbo.Tenants (
            TenantId uniqueidentifier NOT NULL,
            OrganizationId uniqueidentifier NOT NULL,
            Code nvarchar(64) NOT NULL,
            Name nvarchar(200) NOT NULL,
            IsActive bit NOT NULL CONSTRAINT DF_Tenants_IsActive DEFAULT (0),
            SecurityRevision bigint NOT NULL CONSTRAINT DF_Tenants_SecurityRevision DEFAULT (0),
            InsertDate datetime2 NOT NULL CONSTRAINT DF_Tenants_InsertDate DEFAULT SYSUTCDATETIME(),
            InsertUserId int NULL,
            UpdateDate datetime2 NULL,
            UpdateUserId int NULL,
            CONSTRAINT PK_Tenants PRIMARY KEY (TenantId),
            CONSTRAINT UQ_Tenants_OrganizationId_Code UNIQUE (OrganizationId, Code),
            CONSTRAINT FK_Tenants_Organizations FOREIGN KEY (OrganizationId) REFERENCES dbo.Organizations (OrganizationId),
            CONSTRAINT CK_Tenants_SecurityRevision CHECK (SecurityRevision >= 0)
        );

        CREATE TABLE dbo.TenantMemberships (
            TenantId uniqueidentifier NOT NULL,
            UserId int NOT NULL,
            IsActive bit NOT NULL CONSTRAINT DF_TenantMemberships_IsActive DEFAULT (0),
            SecurityRevision bigint NOT NULL CONSTRAINT DF_TenantMemberships_SecurityRevision DEFAULT (0),
            InsertDate datetime2 NOT NULL CONSTRAINT DF_TenantMemberships_InsertDate DEFAULT SYSUTCDATETIME(),
            InsertUserId int NULL,
            UpdateDate datetime2 NULL,
            UpdateUserId int NULL,
            CONSTRAINT PK_TenantMemberships PRIMARY KEY (TenantId, UserId),
            CONSTRAINT FK_TenantMemberships_Tenants FOREIGN KEY (TenantId) REFERENCES dbo.Tenants (TenantId),
            CONSTRAINT FK_TenantMemberships_Users FOREIGN KEY (UserId) REFERENCES dbo.Users (UserId),
            CONSTRAINT CK_TenantMemberships_SecurityRevision CHECK (SecurityRevision >= 0)
        );

        CREATE INDEX IX_TenantMemberships_UserId_TenantId ON dbo.TenantMemberships (UserId, TenantId);
        """);

    public override void Down() =>
        throw new NotSupportedException("Tenant catalog records are retained during application rollback.");
}
