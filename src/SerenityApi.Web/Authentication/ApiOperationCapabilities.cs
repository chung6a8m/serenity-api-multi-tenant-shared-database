using OpenIddict.Abstractions;
using SerenityApi.Warehouse;
using SerenityApi.Administration;
using System.Security.Claims;

namespace SerenityApi.Authentication;

internal static class ApiOperationCapabilities
{
    internal sealed record Requirements(string[] Scopes, string[] Permissions);

    private static readonly Requirements BearerOnly = new([], []);
    private static readonly Requirements WarehouseRead = new([ProofAuthentication.WarehouseScope], [WarehousePermissionKeys.Read]);
    private static readonly Requirements AdministrationRead = new([ProofAuthentication.AdministrationReadScope],
        [PermissionKeys.Security]);
    private static readonly Requirements AdministrationWrite = new(
        [ProofAuthentication.AdministrationReadScope, ProofAuthentication.AdministrationWriteScope], [PermissionKeys.Security]);
    private static readonly Requirements AdministrationCredentials = new(AdministrationWrite.Scopes,
        [PermissionKeys.Security, PermissionKeys.Credentials]);
    private static readonly IReadOnlyDictionary<string, Requirements> Operations = new Dictionary<string, Requirements>(StringComparer.Ordinal)
    {
        ["AdminUserCreate"] = AdministrationCredentials,
        ["AdminUserUpdate"] = AdministrationWrite,
        ["AdminUserDelete"] = AdministrationWrite,
        ["AdminUserSetPassword"] = AdministrationCredentials,
        ["AdminUserList"] = AdministrationRead,
        ["AdminUserRetrieve"] = AdministrationRead,
        ["AdminRoleCreate"] = AdministrationWrite,
        ["AdminRoleUpdate"] = AdministrationWrite,
        ["AdminRoleDelete"] = AdministrationWrite,
        ["AdminUserRoleUpdate"] = AdministrationWrite,
        ["AdminRoleList"] = AdministrationRead,
        ["AdminRoleLookup"] = AdministrationRead,
        ["AdminRoleReference"] = AdministrationRead,
        ["AdminRoleRetrieve"] = AdministrationRead,
        ["AdminUserRoleList"] = AdministrationRead,
        ["AdminUserPermissionEffective"] = AdministrationRead,
        ["AdminUserPermissionUpdate"] = AdministrationWrite,
        ["AdminRolePermissionUpdate"] = AdministrationWrite,
        ["AdminUserPermissionList"] = AdministrationRead,
        ["AdminUserPermissionListRolePermissions"] = AdministrationRead,
        ["AdminRolePermissionList"] = AdministrationRead,
        ["AdminPermissionList"] = AdministrationRead,
        ["AdminPermissionTree"] = AdministrationRead,
        ["GetMe"] = BearerOnly,
        ["ListSessions"] = BearerOnly,
        ["RevokeAllSessions"] = BearerOnly,
        ["RevokeSession"] = BearerOnly,
        ["WarehouseList"] = WarehouseRead,
        ["WarehouseLookup"] = WarehouseRead,
        ["WarehouseRetrieve"] = WarehouseRead,
        ["WarehouseCreate"] = Write(WarehousePermissionKeys.Create),
        ["WarehouseUpdate"] = Write(WarehousePermissionKeys.Update),
        ["WarehouseDelete"] = Write(WarehousePermissionKeys.Delete)
    };

    internal static Requirements ForOperation(string operationId) => Operations[operationId];

    internal static IEnumerable<string> PublishedIds => Operations.Keys;

    internal static (string[] Permissions, string[] Operations) ForCaller(ClaimsPrincipal caller, IPermissionService permissions)
    {
        var applicable = Operations.Where(entry => entry.Value.Scopes.All(scope => caller.HasScope(scope)) &&
            entry.Value.Permissions.All(permissions.HasPermission)).ToArray();
        return (applicable.SelectMany(entry => entry.Value.Permissions).Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal).ToArray(),
            applicable.Select(entry => entry.Key).Order(StringComparer.Ordinal).ToArray());
    }

    private static Requirements Write(string permission) =>
        new([ProofAuthentication.WarehouseScope, ProofAuthentication.WarehouseWriteScope], [WarehousePermissionKeys.Read, permission]);
}
