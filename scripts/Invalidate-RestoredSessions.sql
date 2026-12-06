-- Run with sqlcmd -b against the isolated restored database, with all app processes stopped.
-- ExpectedDatabase must be a validated SQL identifier passed with sqlcmd -v.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;

IF DB_ID() <= 4 OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> N'$(ExpectedDatabase)' COLLATE Latin1_General_100_BIN2
    THROW 51040, 'Wrong database for the restore invalidation gate.', 1;

IF ISNULL(CONVERT(nvarchar(60), DATABASEPROPERTYEX(DB_NAME(), 'UserAccess')), '') <> 'RESTRICTED_USER'
    THROW 51041, 'Run the restore invalidation gate in RESTRICTED_USER mode.', 1;

IF @@TRANCOUNT <> 0
    THROW 51042, 'Use a dedicated session for the restore invalidation gate.', 1;

IF COL_LENGTH(N'dbo.Users', N'SecurityRevision') IS NULL
    OR OBJECT_ID(N'dbo.AccountTokenRevocations', N'U') IS NULL
    OR OBJECT_ID(N'auth.TokenFamilies', N'U') IS NULL
    OR OBJECT_ID(N'auth.BrowserLoginSessions', N'U') IS NULL
    OR OBJECT_ID(N'auth.OpenIddictTokens', N'U') IS NULL
    OR OBJECT_ID(N'auth.OpenIddictAuthorizations', N'U') IS NULL
    OR NOT EXISTS (
        SELECT 1 FROM sys.triggers
        WHERE object_id = OBJECT_ID(N'dbo.Users_QueueTokenRevocation', N'TR')
          AND is_disabled = 0
    )
    THROW 51043, 'Restore security schema is incomplete. Keep ingress closed.', 1;

DECLARE @recoveredAt datetimeoffset(7) = SYSUTCDATETIME();
DECLARE @accounts int, @browserLogins int, @families int, @clientGenerations int = 0;

BEGIN TRY
    BEGIN TRANSACTION;

    -- The account trigger enqueues revision cleanup in the same transaction.
    UPDATE dbo.Users SET SecurityRevision = SecurityRevision + 1;
    SET @accounts = @@ROWCOUNT;

    UPDATE auth.BrowserLoginSessions SET RevokedAt = @recoveredAt WHERE RevokedAt IS NULL;
    SET @browserLogins = @@ROWCOUNT;

    -- Keep existing tombstones and their cleanup state so unfinished work remains durable.
    UPDATE auth.TokenFamilies SET RevokedAt = @recoveredAt WHERE RevokedAt IS NULL;
    SET @families = @@ROWCOUNT;

    -- Keep restored registrations and tombstones, but never reuse the restored generation for issuance.
    IF OBJECT_ID(N'auth.ManagedClients', N'U') IS NOT NULL
        EXEC sys.sp_executesql N'
            UPDATE auth.ManagedClients SET Generation = Generation + 1;
            SET @affected = @@ROWCOUNT;',
            N'@affected int OUTPUT', @affected = @clientGenerations OUTPUT;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

SELECT DB_NAME() AS RestoredDatabase, @recoveredAt AS CutoverUtc, @accounts AS AccountsAdvanced,
    @browserLogins AS BrowserLoginsRevoked, @families AS TokenFamiliesRevoked,
    @clientGenerations AS ManagedClientGenerationsAdvanced;
