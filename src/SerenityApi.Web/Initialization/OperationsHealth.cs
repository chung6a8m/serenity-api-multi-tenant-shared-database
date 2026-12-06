using Microsoft.Data.SqlClient;
using SerenityApi.Authentication;
using SerenityApi.Warehouse;
using System.Data;

namespace SerenityApi.Initialization;

internal sealed class OperationsHealth(IConfiguration configuration, ILogger<OperationsHealth> logger)
{
    private int databaseUnavailable;
    private int keysUnavailable;
    private int clientUnavailable;

    internal static IResult ProbeResponse(HttpContext context, bool ready)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Json(new { Status = ready ? "ok" : "unavailable" }, JSON.Defaults.Strict,
            statusCode: ready ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
    }

    internal async Task<bool> DatabaseReadyAsync(bool administrationReads, bool administrationWrites, bool tenantProof, bool warehouseCutover,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await using var connection = NewConnection();
            await connection.OpenAsync(deadline.Token);
            if (warehouseCutover &&
                !await TenantWarehouseCutover.IsReadyAsync(connection, deadline.Token))
                return false;

            using var command = connection.CreateCommand();
            command.CommandTimeout = 5;
            // Resolve the schema and permissions of both migration owners with one bounded round trip.
            command.CommandText = """
                IF @warehouseCutover = 0 AND COLUMNPROPERTY(OBJECT_ID(N'dbo.Warehouses'), N'TenantId', 'AllowsNull') = 0
                    THROW 51044, 'Warehouse schema requires the tenant cutover host profile.', 1;

                IF COALESCE(CONVERT(nvarchar(60), DATABASEPROPERTYEX(DB_NAME(), 'Updateability')), '') <> 'READ_WRITE'
                    OR COALESCE(CONVERT(nvarchar(60), DATABASEPROPERTYEX(DB_NAME(), 'UserAccess')), '') <> 'MULTI_USER'
                    OR NOT EXISTS (
                        SELECT 1 FROM sys.triggers
                        WHERE object_id = OBJECT_ID(N'dbo.Users_QueueTokenRevocation', N'TR')
                            AND parent_id = OBJECT_ID(N'dbo.Users', N'U') AND is_disabled = 0
                    )
                    THROW 51044, 'Security database readiness preconditions failed.', 1;
                SELECT TOP (0) SecurityRevision, IsActive, Version FROM dbo.Users;
                IF @administrationReads = 1
                BEGIN
                    SELECT TOP (0) RoleId, Version FROM dbo.Roles;
                    SELECT TOP (0) UserId, RoleId FROM dbo.UserRoles;
                    SELECT TOP (0) UserId, PermissionKey, Granted FROM dbo.UserPermissions;
                    SELECT TOP (0) RoleId, PermissionKey FROM dbo.RolePermissions;
                END;
                SELECT TOP (0) ClientId, ApplicationId, Generation FROM auth.ManagedClients;
                SELECT TOP (0) * FROM dbo.PermissionGeneration;
                SELECT TOP (0) * FROM dbo.Warehouses;
                SELECT TOP (0) UserId, SecurityRevision, CompletedAt FROM dbo.AccountTokenRevocations;
                SELECT TOP (0) Id, SecurityRevision, ClientGeneration, TenantId, TenantAuthorityVersion, RevokedAt, CleanupCompletedAt FROM auth.TokenFamilies;
                IF @tenantProof = 1
                BEGIN
                    SELECT TOP (0) TenantId, Name, IsActive, SecurityRevision, PermissionRevision FROM dbo.Tenants;
                    SELECT TOP (0) TenantId, RoleId FROM dbo.TenantRoles;
                    SELECT TOP (0) TenantId, RoleId, PermissionKey FROM dbo.TenantRolePermissions;
                    SELECT TOP (0) TenantId, UserId, RoleId FROM dbo.TenantUserRoles;
                    SELECT TOP (0) TenantId, UserId, PermissionKey, Granted FROM dbo.TenantUserPermissions;
                    SELECT TOP (0) TenantId, ActorUserId, TargetUserId, TargetRoleId, Operation FROM dbo.TenantAdministrationAudit;
                    IF EXISTS (
                        SELECT 1 FROM (VALUES
                            (N'dbo.Tenants', N'UPDATE'),
                            (N'dbo.TenantMemberships', N'UPDATE'),
                            (N'dbo.TenantRoles', N'INSERT'),
                            (N'dbo.TenantRolePermissions', N'INSERT'), (N'dbo.TenantRolePermissions', N'DELETE'),
                            (N'dbo.TenantUserRoles', N'INSERT'), (N'dbo.TenantUserRoles', N'DELETE'),
                            (N'dbo.TenantUserPermissions', N'INSERT'), (N'dbo.TenantUserPermissions', N'DELETE'),
                            (N'dbo.TenantAdministrationAudit', N'INSERT')
                        ) required(ObjectName, PermissionName)
                        WHERE COALESCE(HAS_PERMS_BY_NAME(required.ObjectName, 'OBJECT', required.PermissionName), 0) <> 1
                    )
                        THROW 51045, 'Tenant administration write permissions are unavailable.', 1;
                    SELECT TOP (0) TenantId, UserId, IsActive, SecurityRevision, MembershipStamp FROM dbo.TenantMemberships;
                    IF (SELECT COUNT(*) FROM sys.triggers WHERE is_disabled = 0 AND object_id IN (
                        OBJECT_ID(N'dbo.TR_Tenants_AuthorityRevision', N'TR'),
                        OBJECT_ID(N'dbo.TR_TenantMemberships_AuthorityRevision', N'TR')
                    )) <> 2
                        THROW 51044, 'Tenant authority triggers are unavailable.', 1;
                END;
                SELECT TOP (0) Id, RevokedAt FROM auth.BrowserLoginSessions;
                SELECT TOP (0) Id, ClientId FROM auth.OpenIddictApplications;
                SELECT TOP (0) Id, Status FROM auth.OpenIddictAuthorizations;
                SELECT TOP (0) Id, Status FROM auth.OpenIddictTokens;
                SELECT TOP (0) Id, Name FROM auth.OpenIddictScopes;
                IF EXISTS (
                    SELECT 1
                    FROM (VALUES
                        (N'dbo.Users', N'UPDATE'),
                        (N'dbo.AccountTokenRevocations', N'UPDATE'),
                        (N'dbo.Warehouses', N'INSERT'),
                        (N'dbo.Warehouses', N'UPDATE'),
                        (N'dbo.Warehouses', N'DELETE'),
                        (N'auth.BrowserLoginSessions', N'INSERT'),
                        (N'auth.BrowserLoginSessions', N'UPDATE'),
                        (N'auth.TokenFamilies', N'INSERT'),
                        (N'auth.TokenFamilies', N'UPDATE'),
                        (N'auth.OpenIddictAuthorizations', N'INSERT'),
                        (N'auth.OpenIddictAuthorizations', N'UPDATE'),
                        (N'auth.OpenIddictTokens', N'INSERT'),
                        (N'auth.OpenIddictTokens', N'UPDATE')
                    ) AS required(ObjectName, PermissionName)
                    WHERE COALESCE(HAS_PERMS_BY_NAME(required.ObjectName, 'OBJECT', required.PermissionName), 0) <> 1
                )
                    THROW 51045, 'Required security or business write permissions are unavailable.', 1;

                IF @administrationWrites = 1 AND COL_LENGTH(N'dbo.AdministrationAudit', N'PermissionDelta') IS NULL
                    THROW 51044, 'Administration audit schema is unavailable.', 1;

                IF @administrationWrites = 1 AND EXISTS (
                    SELECT 1
                    FROM (VALUES
                        (N'dbo.Users', N'INSERT'),
                        (N'dbo.Users', N'DELETE'),
                        (N'dbo.Roles', N'INSERT'),
                        (N'dbo.Roles', N'UPDATE'),
                        (N'dbo.Roles', N'DELETE'),
                        (N'dbo.UserRoles', N'INSERT'),
                        (N'dbo.UserRoles', N'DELETE'),
                        (N'dbo.UserPermissions', N'INSERT'),
                        (N'dbo.UserPermissions', N'DELETE'),
                        (N'dbo.RolePermissions', N'INSERT'),
                        (N'dbo.RolePermissions', N'DELETE'),
                        (N'dbo.AdministrationAudit', N'INSERT')
                    ) AS required(ObjectName, PermissionName)
                    WHERE COALESCE(HAS_PERMS_BY_NAME(required.ObjectName, 'OBJECT', required.PermissionName), 0) <> 1
                )
                    THROW 51045, 'Required administration write permissions are unavailable.', 1;
                """;
            command.Parameters.Add("@administrationReads", SqlDbType.Bit).Value = administrationReads;
            command.Parameters.Add("@administrationWrites", SqlDbType.Bit).Value = administrationWrites;
            command.Parameters.Add("@tenantProof", SqlDbType.Bit).Value = tenantProof;
            command.Parameters.Add("@warehouseCutover", SqlDbType.Bit).Value = warehouseCutover;
            await command.ExecuteNonQueryAsync(deadline.Token);
            if (Interlocked.Exchange(ref databaseUnavailable, 0) != 0)
                logger.LogInformation("Security database readiness recovered.");
            return true;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            exception is SqlException or InvalidOperationException or OperationCanceledException or ArgumentException)
        {
            if (Interlocked.Exchange(ref databaseUnavailable, 1) == 0)
                logger.LogWarning("Security database readiness failed with {FailureCategory} and SQL error {SqlErrorNumber}.",
                    exception.GetType().Name, (exception as SqlException)?.Number);
            return false;
        }
    }

    internal async Task WarnOnStaleCleanupAsync(TimeProvider clock, CancellationToken cancellationToken)
    {
        var warningAge = TimeSpan.FromSeconds(configuration.GetValue("Operations:CleanupWarningAgeSeconds", 300));
        var now = clock.GetUtcNow();
        await using var connection = NewConnection();
        await connection.OpenAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandTimeout = 5;
        command.CommandText = """
            SELECT 'Account', MIN(CreatedAt) FROM dbo.AccountTokenRevocations WHERE CompletedAt IS NULL AND CreatedAt <= @cutoff
            UNION ALL
            SELECT 'TokenFamily', MIN(RevokedAt) FROM auth.TokenFamilies WHERE CleanupCompletedAt IS NULL AND RevokedAt <= @cutoff;
            """;
        command.Parameters.Add("@cutoff", SqlDbType.DateTimeOffset).Value = now - warningAge;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!reader.IsDBNull(1))
                logger.LogWarning("Revocation cleanup backlog is stale for {Queue}; oldest item age is {AgeSeconds} seconds.",
                    reader.GetString(0), (long)(now - reader.GetDateTimeOffset(1)).TotalSeconds);
        }
    }

    internal bool KeysReady(ManagedAuthenticationKeys keys, IServiceProvider services)
    {
        var ready = keys.ActiveCertificatesAreValid();
        if (ready)
        {
            try
            {
                keys.ValidateKeyRing(services);
            }
            catch (InvalidOperationException)
            {
                ready = false;
            }
        }

        if (ready && Interlocked.Exchange(ref keysUnavailable, 0) != 0)
            logger.LogInformation("Authentication key readiness recovered.");
        else if (!ready && Interlocked.Exchange(ref keysUnavailable, 1) == 0)
            logger.LogWarning("Authentication key readiness failed with {FailureCategory}.",
                keys.ActiveCertificatesAreValid() ? "CookieKeyRingUnavailable" : "TokenCertificateInvalid");
        return ready;
    }

    internal async Task<bool> ManagedClientReadyAsync(ManagedClientRegistry registry, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        bool ready;
        try
        {
            ready = await registry.IsReadyAsync(deadline.Token);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            exception is SqlException or InvalidOperationException or OperationCanceledException)
        {
            ready = false;
        }

        if (ready && Interlocked.Exchange(ref clientUnavailable, 0) != 0)
            logger.LogInformation("Managed client registration readiness recovered.");
        else if (!ready && Interlocked.Exchange(ref clientUnavailable, 1) == 0)
            logger.LogWarning("Managed client registration readiness failed. Verify the configured client against the auth store.");
        return ready;
    }

    private SqlConnection NewConnection()
    {
        var settings = new SqlConnectionStringBuilder(configuration["ConnectionStrings:Default:ConnectionString"]);
        settings.ConnectTimeout = settings.ConnectTimeout == 0 ? 5 : Math.Min(settings.ConnectTimeout, 5);
        return new SqlConnection(settings.ConnectionString);
    }
}
