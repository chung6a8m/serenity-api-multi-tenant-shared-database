using System.Text.Json.Serialization;

namespace SerenityApi.Administration;

public record AdminPageRequest
{
    public int? Skip { get; init; }
    public int? Take { get; init; }
    public string? Search { get; init; }
    public string[]? Sort { get; init; }
}

public sealed record AdminUserListRequest : AdminPageRequest
{
    public bool? IsActive { get; init; }
    public int? RoleId { get; init; }
}

public sealed record AdminUserIdRequest(int UserId);
public sealed record AdminRoleIdRequest(int RoleId);
public sealed record AdminPermissionListRequest(int? Skip, int? Take, string? Search);

public sealed class AdminUser
{
    public int UserId { get; init; }
    public string Username { get; init; } = null!;
    public string DisplayName { get; init; } = null!;
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? Email { get; init; }
    public bool IsActive { get; init; }
    public Guid Version { get; init; }
}

public sealed class AdminRole
{
    public int RoleId { get; init; }
    public string RoleName { get; init; } = null!;
    public Guid Version { get; init; }
}

public sealed record AdminUserRetrieveResponse(AdminUser Entity);
public sealed record AdminRoleRetrieveResponse(AdminRole Entity);
public sealed record AdminPage<T>(T[] Entities, int Skip, int Take, bool More, int TotalCount);
public sealed record AdminUserRoleListResponse(int UserId, Guid Version, int[] RoleIds);
public sealed record AdminUserPermission(string PermissionKey, bool Granted);
public sealed record AdminUserPermissionListResponse(int UserId, Guid Version, AdminUserPermission[] Permissions);
public sealed record AdminUserRolePermissionsResponse(int UserId, Guid Version, string[] PermissionKeys);
public sealed record AdminRolePermissionListResponse(int RoleId, Guid Version, string[] PermissionKeys);
public sealed record AdminPermissionInfo(string PermissionKey, string Title, string Group, string[] Implies, bool CanGrant);
