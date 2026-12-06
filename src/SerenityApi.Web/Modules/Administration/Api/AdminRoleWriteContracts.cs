namespace SerenityApi.Administration;

public sealed record AdminRoleCreateRequest(string RoleName);
public sealed record AdminRolePatch(string RoleName);
public sealed record AdminRoleUpdateRequest(int RoleId, Guid Version, AdminRolePatch Entity);
public sealed record AdminRoleDeleteRequest(int RoleId, Guid Version);
public sealed record AdminRoleVersionResponse(int RoleId, Guid Version);
public sealed record AdminUserRoleUpdateRequest(int UserId, Guid Version, int[] RoleIds);
