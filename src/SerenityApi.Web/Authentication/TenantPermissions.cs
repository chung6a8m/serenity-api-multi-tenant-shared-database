using SerenityApi.Warehouse;
using System.Data;

namespace SerenityApi.Authentication;

internal static class TenantPermissions
{
    internal const string Admin = "Tenant:Admin";

    internal static bool IsDelegable(string? key) => key is WarehousePermissionKeys.Read or WarehousePermissionKeys.Create
        or WarehousePermissionKeys.Update or WarehousePermissionKeys.Delete;

    private const string EffectiveSql = """
        SELECT candidate.PermissionKey
        FROM (
            SELECT PermissionKey FROM dbo.TenantUserPermissions WITH (HOLDLOCK)
            WHERE TenantId = @tenantId AND UserId = @userId AND Granted = 1
            UNION
            SELECT p.PermissionKey
            FROM dbo.TenantUserRoles r WITH (HOLDLOCK)
            JOIN dbo.TenantRolePermissions p WITH (HOLDLOCK) ON p.TenantId = r.TenantId AND p.RoleId = r.RoleId
            WHERE r.TenantId = @tenantId AND r.UserId = @userId
        ) candidate
        WHERE EXISTS (
            SELECT 1 FROM dbo.TenantMemberships m WITH (HOLDLOCK)
            JOIN dbo.Tenants t WITH (HOLDLOCK) ON t.TenantId = m.TenantId AND t.IsActive = 1
            JOIN dbo.Users u WITH (HOLDLOCK) ON u.UserId = m.UserId AND u.IsActive = 1
            WHERE m.TenantId = @tenantId AND m.UserId = @userId AND m.IsActive = 1
        ) AND NOT EXISTS (
            SELECT 1 FROM dbo.TenantUserPermissions d WITH (HOLDLOCK)
            WHERE d.TenantId = @tenantId AND d.UserId = @userId AND d.PermissionKey = candidate.PermissionKey AND d.Granted = 0
        ) ORDER BY candidate.PermissionKey;
        """;

    internal static bool Has(ISqlConnections connections, ITenantContext tenant, string permission)
    {
        if (permission != Admin && !IsDelegable(permission))
            return false;

        try
        {
            using var connection = connections.NewFor<WarehouseRow>();
            connection.SetCommandTimeout(WarehouseEndpoint.QueryTimeoutSeconds);
            using var unitOfWork = new UnitOfWork(connection);
            var activeTenant = SqlMapper.Query<int>(connection, """
                SELECT 1 FROM dbo.Tenants WITH (HOLDLOCK) WHERE TenantId = @tenantId AND IsActive = 1;
                """, new { tenantId = tenant.TenantId }).Any();
            var allowed = activeTenant && SqlMapper.Query<string>(connection, EffectiveSql,
                new { tenantId = tenant.TenantId, userId = tenant.UserId }).Contains(permission, StringComparer.Ordinal);
            unitOfWork.Commit();
            return allowed;
        }
        catch (Exception exception) when (SecurityAuthorityUnavailableException.IsSqlFailure(exception))
        {
            throw new SecurityAuthorityUnavailableException(exception);
        }
    }

    internal static async Task<string[]> ReadAsync(IDbConnection connection, Guid tenantId, int userId,
        CancellationToken cancellationToken, IDbTransaction? transaction = null) =>
        (await SqlMapper.QueryAsync<string>(connection, EffectiveSql, new { tenantId, userId }, transaction,
            cancellationToken: cancellationToken)).ToArray();

    internal static async Task RequireAsync(IDbConnection connection, ITenantContext tenant, string permission,
        CancellationToken cancellationToken)
    {
        var permissions = await SecurityAuthorityUnavailableException.ReadAsync(
            () => ReadAsync(connection, tenant.TenantId, tenant.UserId, cancellationToken));
        if (!permissions.Contains(permission, StringComparer.Ordinal))
            throw new ValidationError("AccessDenied", null, "The bearer token does not grant access.");
    }
}
