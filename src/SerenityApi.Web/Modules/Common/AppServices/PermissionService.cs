using System.Security.Claims;
using SerenityApi.Administration;
using SerenityApi.Authentication;
using SerenityApi.Warehouse;

namespace SerenityApi.AppServices;

public class PermissionService(ITwoLevelCache cache,
    ISqlConnections sqlConnections,
    ITypeSource typeSource,
    IUserAccessor userAccessor,
    IRolePermissionService rolePermissions,
    IHttpContextAccessor httpContext,
    IConfiguration configuration,
    IHttpContextItemsAccessor? httpContextItemsAccessor = null,
    IOptions<PermissionServiceOptions>? options = null) :
    BasePermissionService<UserPermissionRow, UserRoleRow>(cache, sqlConnections, typeSource,
        userAccessor, rolePermissions, httpContextItemsAccessor, options), IPermissionService
{
    // the super admins come from the PermissionService:SuperAdmins setting, "admin" by default
    private readonly PermissionGeneration generation = new(sqlConnections, httpContextItemsAccessor);

    private readonly bool warehouseCutoverEnabled = configuration.GetValue<bool>(TenantWarehouseCutover.Setting);

    bool IPermissionService.HasPermission(string permission)
    {
        var http = httpContext.HttpContext;
        if (http is not null && TenantProof.IsEndpoint(http))
            return http.Features.Get<ITenantContext>() is not null && (permission == WarehousePermissionKeys.Read ||
                warehouseCutoverEnabled && permission is WarehousePermissionKeys.Create or WarehousePermissionKeys.Update or WarehousePermissionKeys.Delete);

        return base.HasPermission(permission);
    }

    protected override string GetUserPermissionsCacheKey(ClaimsPrincipal user) =>
        generation.CacheKey(base.GetUserPermissionsCacheKey(user));

    protected override string GetUserRolesCacheKey(ClaimsPrincipal user) =>
        generation.CacheKey(base.GetUserRolesCacheKey(user));

    protected override TimeSpan GetUserPermissionsCacheDuration() => PermissionGeneration.CacheDuration;

    protected override TimeSpan GetUserRolesCacheDuration() => PermissionGeneration.CacheDuration;

    protected override bool? UserHasPermission(ClaimsPrincipal user, string permission)
    {
        try
        {
            return base.UserHasPermission(user, permission);
        }
        catch (Exception exception) when (SecurityAuthorityUnavailableException.IsSqlFailure(exception))
        {
            throw new SecurityAuthorityUnavailableException(exception);
        }
    }
}
