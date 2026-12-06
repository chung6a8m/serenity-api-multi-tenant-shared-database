using SerenityApi.Administration;

namespace SerenityApi.AppServices;

public class RolePermissionService(ITwoLevelCache cache, ISqlConnections sqlConnections, ITypeSource typeSource,
    IHttpContextItemsAccessor? httpContextItemsAccessor = null)
    : BaseRolePermissionService<RolePermissionRow>(cache, sqlConnections, typeSource)
{
    private readonly PermissionGeneration generation = new(sqlConnections, httpContextItemsAccessor);

    protected override string GetCacheKey(string role) =>
        generation.CacheKey(base.GetCacheKey(role));

    protected override TimeSpan GetCacheDuration() => PermissionGeneration.CacheDuration;
}
