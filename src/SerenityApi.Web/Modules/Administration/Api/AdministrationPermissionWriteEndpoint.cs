using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using SerenityApi.Authentication;
using SerenityApi.Initialization;

namespace SerenityApi.Administration;

[Route("api/v1/Administration")]
[ApiExplorerSettings(GroupName = "administration", IgnoreApi = false)]
[EnableCors(ProofAuthentication.WebProbeCorsPolicy)]
[DefaultConnection]
[Authorize(Policy = "AdministrationRead")]
[Authorize(Policy = "AdministrationWrite")]
[IgnoreAntiforgeryToken]
[ServiceAuthorize(PermissionKeys.Security)]
[ApiServiceErrors]
public sealed class AdministrationPermissionWriteEndpoint : AdministrationMutationEndpoint
{
    [HttpPost("UserPermission/Update"), AdminJsonRequest(association: true)]
    public async Task<ActionResult<AdminUserVersionResponse>> UpdateUserPermissions(
        IUnitOfWork unit, AdminUserPermissionUpdateRequest request, [FromServices] AdministrationPermissionWriter writer,
        CancellationToken cancellationToken) =>
        ConfirmCommit(unit, await writer.ReplaceUserPermissionsAsync(unit, User, request, HttpContext.TraceIdentifier, cancellationToken));

    [HttpPost("RolePermission/Update"), AdminJsonRequest(association: true)]
    public async Task<ActionResult<AdminRoleVersionResponse>> UpdateRolePermissions(
        IUnitOfWork unit, AdminRolePermissionUpdateRequest request, [FromServices] AdministrationPermissionWriter writer,
        CancellationToken cancellationToken) =>
        ConfirmCommit(unit, await writer.ReplaceRolePermissionsAsync(unit, User, request, HttpContext.TraceIdentifier, cancellationToken));
}
