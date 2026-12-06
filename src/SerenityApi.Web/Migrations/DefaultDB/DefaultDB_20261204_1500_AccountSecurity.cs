using FluentMigrator;

namespace SerenityApi.Migrations.DefaultDB;

[DefaultDB, MigrationKey(20261204_1500)]
public sealed class DefaultDB_20261204_1500_AccountSecurity : Migration
{
    public override void Up()
    {
        Alter.Table("Users").AddColumn("SecurityRevision").AsInt64().NotNullable().WithDefaultValue(0L);
        Execute.Sql("""
            CREATE TABLE dbo.AccountTokenRevocations (
                UserId int NOT NULL,
                SecurityRevision bigint NOT NULL,
                CreatedAt datetimeoffset NOT NULL DEFAULT SYSUTCDATETIME(),
                Attempts int NOT NULL DEFAULT 0,
                CompletedAt datetimeoffset NULL,
                CONSTRAINT PK_AccountTokenRevocations PRIMARY KEY (UserId, SecurityRevision)
            );
            CREATE INDEX IX_AccountTokenRevocations_Pending
                ON dbo.AccountTokenRevocations (Attempts, CreatedAt, UserId, SecurityRevision)
                INCLUDE (CompletedAt) WHERE CompletedAt IS NULL;
            """);

        // Status and hard-delete writes have no HTTP admin surface yet. Guard every SQL writer,
        // including future Serenity handlers, with the same account transaction.
        Execute.Sql("""
            CREATE TRIGGER dbo.Users_QueueTokenRevocation ON dbo.Users
            AFTER UPDATE, DELETE AS
            BEGIN
                SET NOCOUNT ON;
                IF TRIGGER_NESTLEVEL(OBJECT_ID(N'dbo.Users_QueueTokenRevocation'), 'AFTER', 'DML') > 1 RETURN;

                UPDATE currentUser
                    SET SecurityRevision = previousUser.SecurityRevision + 1
                    FROM dbo.Users AS currentUser
                    INNER JOIN inserted AS updatedUser ON updatedUser.UserId = currentUser.UserId
                    INNER JOIN deleted AS previousUser ON previousUser.UserId = currentUser.UserId
                    WHERE updatedUser.IsActive <> previousUser.IsActive
                        AND updatedUser.SecurityRevision = previousUser.SecurityRevision;

                INSERT INTO dbo.AccountTokenRevocations (UserId, SecurityRevision)
                    SELECT previousUser.UserId, COALESCE(currentUser.SecurityRevision, previousUser.SecurityRevision + 1)
                    FROM deleted AS previousUser
                    LEFT JOIN dbo.Users AS currentUser ON currentUser.UserId = previousUser.UserId
                    WHERE currentUser.UserId IS NULL OR currentUser.SecurityRevision <> previousUser.SecurityRevision;
            END;
            """);
    }

    public override void Down() => throw new NotSupportedException(
        "Removing account security state can restore access for revoked credentials.");
}
