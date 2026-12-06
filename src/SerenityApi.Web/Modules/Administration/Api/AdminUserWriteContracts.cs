namespace SerenityApi.Administration;

public sealed class AdminUserCreateRequest
{
    public required string Username { get; init; }
    public required string DisplayName { get; init; }
    public string? Email { get; init; }
    public required string InitialPassword { get; init; }
}

public sealed class AdminUserSetPasswordRequest
{
    public required int UserId { get; init; }
    public required Guid Version { get; init; }
    public required string NewPassword { get; init; }
}

public sealed class AdminUserPatch
{
    public string? Username { get; init { field = value; HasUsername = true; } }
    public string? DisplayName { get; init { field = value; HasDisplayName = true; } }
    public string? Email { get; init { field = value; HasEmail = true; } }
    public bool? IsActive { get; init { field = value; HasIsActive = true; } }
    internal bool HasUsername { get; private set; }
    internal bool HasDisplayName { get; private set; }
    internal bool HasEmail { get; private set; }
    internal bool HasIsActive { get; private set; }
}

public sealed record AdminUserUpdateRequest(int UserId, Guid Version, AdminUserPatch Entity);
public sealed record AdminUserDeleteRequest(int UserId, Guid Version);
public sealed record AdminUserVersionResponse(int UserId, Guid Version);
