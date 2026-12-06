-- Inputs supplied by the operator as typed SQL parameters or local variables:
-- @ExpectedDatabase sysname, @ApprovedTenantId uniqueidentifier, @Apply bit,
-- @ExpectedWarehouseCount bigint, @ExpectedApprovalSha256 varbinary(32).
IF @@TRANCOUNT <> 0 OR (@@OPTIONS & 2) = 2
BEGIN
    -- RAISERROR leaves the caller's transaction intact even with XACT_ABORT ON.
    RAISERROR ('Run as a standalone batch with IMPLICIT_TRANSACTIONS OFF.', 16, 1);
    RETURN;
END;

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_ID() <= 4 OR @ExpectedDatabase IS NULL
    OR DATALENGTH(DB_NAME()) <> DATALENGTH(@ExpectedDatabase)
    OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
    THROW 51101, 'Connect explicitly to the expected application database.', 1;
IF @Apply IS NULL OR COL_LENGTH(N'dbo.Warehouses', N'TenantId') IS NULL
    THROW 51102, 'Run as a standalone batch after applying the Warehouse preparation migration.', 1;
IF @ApprovedTenantId IS NULL OR @ApprovedTenantId = '00000000-0000-0000-0000-000000000000'
    THROW 51103, 'Supply the exact tenant approved for the legacy Warehouse data.', 1;
IF @Apply = 1 AND DATABASEPROPERTYEX(DB_NAME(), 'UserAccess') <> 'RESTRICTED_USER'
    THROW 51104, 'Quiesce all writers and set RESTRICTED_USER before applying.', 1;

DECLARE @WarehouseCount bigint, @WarehouseSha256 varbinary(32), @Pending bigint, @Updated bigint = 0;
DECLARE @ServerName sysname = CONVERT(sysname, SERVERPROPERTY('ServerName')), @ApprovalSha256 varbinary(32);
DECLARE @SnapshotSql nvarchar(max) = N'
    SELECT @count = COUNT_BIG(*),
           @sha = HASHBYTES(''SHA2_256'', COALESCE((
               SELECT WarehouseId, Code, Name, Note, ReadOwnerUserId, IsActive, Version,
                      CreatedAtUtc, CreatedByUserId, UpdatedAtUtc, UpdatedByUserId
               FROM dbo.Warehouses ORDER BY WarehouseId FOR JSON PATH, INCLUDE_NULL_VALUES
           ), N''[]''))
    FROM dbo.Warehouses;';
DECLARE @SnapshotParameters nvarchar(100) = N'@count bigint OUTPUT, @sha varbinary(32) OUTPUT';

BEGIN TRY
    BEGIN TRANSACTION;
    -- Hold the Warehouse set stable through the receipt and any update. Protect
    -- the catalog and owner reads through validation and commit.
    SELECT @Pending = COUNT_BIG(*) FROM dbo.Warehouses WITH (TABLOCKX, HOLDLOCK) WHERE TenantId IS NULL;
    IF NOT EXISTS (SELECT 1 FROM dbo.Tenants WITH (HOLDLOCK) WHERE TenantId = @ApprovedTenantId)
        THROW 51103, 'The approved tenant does not exist in this database.', 1;
    IF EXISTS (
        SELECT 1 FROM dbo.Warehouses AS w
        LEFT JOIN dbo.Users AS u WITH (HOLDLOCK) ON u.UserId = w.ReadOwnerUserId
        WHERE w.ReadOwnerUserId IS NOT NULL AND u.UserId IS NULL
    )
        THROW 51105, 'Orphan Warehouse owner found. Resolve inventory before applying.', 1;
    IF EXISTS (
        SELECT 1 FROM dbo.Warehouses AS w
        LEFT JOIN dbo.Tenants AS t WITH (HOLDLOCK) ON t.TenantId = w.TenantId
        WHERE w.TenantId IS NOT NULL AND t.TenantId IS NULL
    )
        THROW 51106, 'Orphan Warehouse tenant found. Resolve inventory before applying.', 1;
    IF EXISTS (SELECT 1 FROM dbo.Warehouses WHERE TenantId <> @ApprovedTenantId)
        THROW 51107, 'Warehouse data contains another tenant assignment. Stop single-tenant backfill.', 1;

    EXEC sys.sp_executesql @SnapshotSql, @SnapshotParameters, @WarehouseCount OUTPUT, @WarehouseSha256 OUTPUT;
    SET @ApprovalSha256 = HASHBYTES('SHA2_256', (
        SELECT @ServerName AS ServerName, DB_NAME() AS DatabaseName, @ApprovedTenantId AS TenantId,
               @WarehouseSha256 AS WarehouseSha256
        FOR JSON PATH, INCLUDE_NULL_VALUES, WITHOUT_ARRAY_WRAPPER
    ));

    IF @Apply = 1
    BEGIN
        IF @ExpectedWarehouseCount IS NULL OR @ExpectedWarehouseCount <> @WarehouseCount
            OR @ExpectedApprovalSha256 IS NULL OR @ExpectedApprovalSha256 <> @ApprovalSha256
            THROW 51108, 'Warehouse count or approval SHA-256 differs from the approved inventory and target.', 1;

        UPDATE dbo.Warehouses SET TenantId = @ApprovedTenantId WHERE TenantId IS NULL;
        SET @Updated = ROWCOUNT_BIG();
        IF @Updated <> @Pending OR EXISTS (
            SELECT 1 FROM dbo.Warehouses WHERE TenantId IS NULL OR TenantId <> @ApprovedTenantId
        )
            THROW 51109, 'Backfill row count or tenant assignment check failed.', 1;

        DECLARE @AfterCount bigint, @AfterSha256 varbinary(32);
        EXEC sys.sp_executesql @SnapshotSql, @SnapshotParameters, @AfterCount OUTPUT, @AfterSha256 OUTPUT;
        IF @AfterCount <> @WarehouseCount OR @AfterSha256 <> @WarehouseSha256
            THROW 51110, 'Backfill changed legacy Warehouse data.', 1;
        SET @Pending = 0;
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;

SELECT @WarehouseCount AS WarehouseCount, @WarehouseSha256 AS WarehouseSha256,
       @Pending AS PendingWarehouseCount, @Updated AS UpdatedWarehouseCount,
       @ApprovalSha256 AS ApprovalSha256, @ServerName AS ServerName,
       DB_NAME() AS DatabaseName, @ApprovedTenantId AS TenantId;
