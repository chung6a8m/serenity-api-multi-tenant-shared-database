using System.Text.Json.Serialization;

namespace SerenityApi.Administration;

public sealed record AdminPermissionOverride(
    [property: JsonRequired] string PermissionKey, [property: JsonRequired] bool Granted);

public sealed record AdminUserPermissionUpdateRequest(int UserId, Guid Version, AdminPermissionOverride[] Permissions);
public sealed record AdminRolePermissionUpdateRequest(int RoleId, Guid Version, string[] PermissionKeys);
public sealed record AdminUserEffectiveResponse(int UserId, bool IsActive, string[] Permissions, Guid Version);
