using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using SerenityApi.Authentication;
using SerenityApi.Initialization;
using SerenityApi.Lookups;
using System.Data;
using System.Text.Json;

namespace SerenityApi.Administration;

[Route("api/v1/Administration")]
[ApiExplorerSettings(GroupName = "administration", IgnoreApi = false)]
[EnableCors(ProofAuthentication.WebProbeCorsPolicy)]
[DefaultConnection]
[Authorize(Policy = "AdministrationRead")]
[IgnoreAntiforgeryToken]
[ServiceAuthorize(PermissionKeys.Security)]
[ApiServiceErrors]
public sealed class AdministrationReadEndpoint : ServiceEndpoint
{
    // Each colon can add both a group object and its Children array to the wire depth.
    private static readonly JsonSerializerOptions PermissionTreeJson = new(JSON.Defaults.Strict) { MaxDepth = 256 };

    [HttpPost("User/List"), AdminJsonRequest]
    public async Task<ActionResult<AdminPage<AdminUser>>> ListUsers(IDbConnection connection, AdminUserListRequest request,
        [FromServices] AdministrationReader reader, CancellationToken cancellationToken) =>
        new Result<AdminPage<AdminUser>>(await reader.ListUsersAsync(connection, request, cancellationToken));

    [HttpPost("User/Retrieve"), AdminJsonRequest]
    public async Task<ActionResult<AdminUserRetrieveResponse>> RetrieveUser(IDbConnection connection, AdminUserIdRequest request,
        [FromServices] AdministrationReader reader, CancellationToken cancellationToken) =>
        new Result<AdminUserRetrieveResponse>(await reader.RetrieveUserAsync(connection, request.UserId, cancellationToken));

    [HttpPost("Role/List"), AdminJsonRequest]
    public async Task<ActionResult<AdminPage<AdminRole>>> ListRoles(IDbConnection connection, AdminPageRequest request,
        [FromServices] AdministrationReader reader, CancellationToken cancellationToken) =>
        new Result<AdminPage<AdminRole>>(await reader.ListRolesAsync(connection, request, cancellationToken));

    [HttpPost("Role/Lookup"), AdminJsonRequest]
    public async Task<ActionResult<AdminRoleLookupResponse>> LookupRoles(IDbConnection connection,
        AdminRoleLookupRequest request, [FromServices] AdminRoleLookupSource source, CancellationToken cancellationToken)
    {
        var page = await LookupExecutor.ReadAsync<AdminRoleLookupItem>(source, connection, request.Search, request.Skip,
            request.Take, AdminRequestLimits.MaximumPageSkip, AdminRequestLimits.InvalidRequest, cancellationToken);
        return new Result<AdminRoleLookupResponse>(new(page.Entities, page.Skip, page.Take, page.More));
    }

    [HttpPost("Role/Reference"), AdminJsonRequest]
    public async Task<ActionResult<AdminRoleReferenceResponse>> ReferenceRoles(IDbConnection connection,
        AdminRoleReferenceRequest request, [FromServices] AdminRoleReference reference, CancellationToken cancellationToken) =>
        new Result<AdminRoleReferenceResponse>(await reference.ReadAsync(connection, request.KnownRevision, cancellationToken));

    [HttpPost("Role/Retrieve"), AdminJsonRequest]
    public async Task<ActionResult<AdminRoleRetrieveResponse>> RetrieveRole(IDbConnection connection, AdminRoleIdRequest request,
        [FromServices] AdministrationReader reader, CancellationToken cancellationToken) =>
        new Result<AdminRoleRetrieveResponse>(await reader.RetrieveRoleAsync(connection, request.RoleId, cancellationToken));

    [HttpPost("UserRole/List"), AdminJsonRequest]
    public async Task<ActionResult<AdminUserRoleListResponse>> ListUserRoles(IDbConnection connection, AdminUserIdRequest request,
        [FromServices] AdministrationReader reader, CancellationToken cancellationToken) =>
        new Result<AdminUserRoleListResponse>(await reader.ListUserRolesAsync(connection, request.UserId, cancellationToken));

    [HttpPost("UserPermission/List"), AdminJsonRequest]
    public async Task<ActionResult<AdminUserPermissionListResponse>> ListUserPermissions(
        IDbConnection connection, AdminUserIdRequest request, [FromServices] AdministrationReader reader,
        CancellationToken cancellationToken) =>
        new Result<AdminUserPermissionListResponse>(await reader.ListUserPermissionsAsync(connection, request.UserId, cancellationToken));

    [HttpPost("UserPermission/ListRolePermissions"), AdminJsonRequest]
    public async Task<ActionResult<AdminUserRolePermissionsResponse>> ListRoleDerivedPermissions(
        IDbConnection connection, AdminUserIdRequest request, [FromServices] AdministrationReader reader,
        CancellationToken cancellationToken) =>
        new Result<AdminUserRolePermissionsResponse>(await reader.ListRoleDerivedPermissionsAsync(connection, request.UserId, cancellationToken));

    [HttpPost("RolePermission/List"), AdminJsonRequest]
    public async Task<ActionResult<AdminRolePermissionListResponse>> ListRolePermissions(
        IDbConnection connection, AdminRoleIdRequest request, [FromServices] AdministrationReader reader,
        CancellationToken cancellationToken) =>
        new Result<AdminRolePermissionListResponse>(await reader.ListRolePermissionsAsync(connection, request.RoleId, cancellationToken));

    [HttpPost("UserPermission/Effective"), AdminJsonRequest]
    public async Task<ActionResult<AdminUserEffectiveResponse>> EffectivePermissions(IDbConnection connection,
        AdminUserIdRequest request, [FromServices] AdministrationReader reader, CancellationToken cancellationToken) =>
        new Result<AdminUserEffectiveResponse>(await reader.ReadEffectiveAsync(connection, request.UserId, cancellationToken));

    [HttpPost("Permission/List"), AdminJsonRequest]
    public ActionResult<AdminPage<AdminPermissionInfo>> ListPermissions(AdminPermissionListRequest request,
        [FromServices] AdministrationReader reader) =>
        new Result<AdminPage<AdminPermissionInfo>>(reader.ListPermissionKeys(request));

    [HttpPost("Permission/Tree"), AdminJsonRequest]
    public ActionResult<AdminPermissionTreeResponse> PermissionTree(AdminPermissionTreeRequest request,
        [FromServices] AdministrationReader reader) =>
        new Result<AdminPermissionTreeResponse>(reader.ReadPermissionTree()) { SerializerOptions = PermissionTreeJson };
}
