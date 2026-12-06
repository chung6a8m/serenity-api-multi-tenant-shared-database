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
public sealed class AdministrationRoleWriteEndpoint : AdministrationMutationEndpoint
{
    [HttpPost("Role/Create"), AdminJsonRequest]
    public async Task<ActionResult<AdminRoleVersionResponse>> CreateRole(IUnitOfWork unit, AdminRoleCreateRequest request,
        [FromServices] AdministrationRoleWriter writer, CancellationToken cancellationToken) =>
        ConfirmCommit(unit, await writer.CreateAsync(unit, User, request, HttpContext.TraceIdentifier, cancellationToken));

    [HttpPost("Role/Update"), AdminJsonRequest]
    public async Task<ActionResult<AdminRoleVersionResponse>> UpdateRole(IUnitOfWork unit, AdminRoleUpdateRequest request,
        [FromServices] AdministrationRoleWriter writer, CancellationToken cancellationToken) =>
        ConfirmCommit(unit, await writer.UpdateAsync(unit, User, request, HttpContext.TraceIdentifier, cancellationToken));

    [HttpPost("Role/Delete"), AdminJsonRequest]
    public async Task<ActionResult<ServiceResponse>> DeleteRole(IUnitOfWork unit, AdminRoleDeleteRequest request,
        [FromServices] AdministrationRoleWriter writer, CancellationToken cancellationToken) =>
        ConfirmCommit(unit, await writer.DeleteAsync(unit, User, request, HttpContext.TraceIdentifier, cancellationToken));

    [HttpPost("UserRole/Update"), AdminJsonRequest(association: true)]
    public async Task<ActionResult<AdminUserVersionResponse>> UpdateUserRoles(IUnitOfWork unit, AdminUserRoleUpdateRequest request,
        [FromServices] AdministrationRoleWriter writer, CancellationToken cancellationToken) =>
        ConfirmCommit(unit, await writer.ReplaceUserRolesAsync(unit, User, request, HttpContext.TraceIdentifier, cancellationToken));
}
