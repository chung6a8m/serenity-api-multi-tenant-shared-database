using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using SerenityApi.Authentication;
using SerenityApi.Initialization;

namespace SerenityApi.Administration;

[Route("api/v1/Administration/User")]
[ApiExplorerSettings(GroupName = "administration", IgnoreApi = false)]
[EnableCors(ProofAuthentication.WebProbeCorsPolicy)]
[DefaultConnection]
[Authorize(Policy = "AdministrationRead")]
[Authorize(Policy = "AdministrationWrite")]
[IgnoreAntiforgeryToken]
[ServiceAuthorize(PermissionKeys.Security)]
[ApiServiceErrors]
public sealed class AdministrationUserWriteEndpoint : AdministrationMutationEndpoint
{
    [HttpPost("Create"), AdminJsonRequest, ServiceAuthorize(PermissionKeys.Credentials, Override = false)]
    public async Task<ActionResult<AdminUserVersionResponse>> Create(IUnitOfWork unit, AdminUserCreateRequest request,
        [FromServices] AdministrationUserWriter writer, CancellationToken cancellationToken) =>
        ConfirmCommit(unit, await writer.CreateAsync(unit, User, request, HttpContext.TraceIdentifier, cancellationToken));

    [HttpPost("Update"), AdminJsonRequest]
    public async Task<ActionResult<AdminUserVersionResponse>> Update(IUnitOfWork unit, AdminUserUpdateRequest request,
        [FromServices] AdministrationUserWriter writer, CancellationToken cancellationToken) =>
        ConfirmCommit(unit, await writer.UpdateAsync(unit, User, request, HttpContext.TraceIdentifier, cancellationToken));

    [HttpPost("SetPassword"), AdminJsonRequest, ServiceAuthorize(PermissionKeys.Credentials, Override = false)]
    public async Task<ActionResult<AdminUserVersionResponse>> SetPassword(IUnitOfWork unit, AdminUserSetPasswordRequest request,
        [FromServices] AdministrationUserWriter writer, CancellationToken cancellationToken) =>
        ConfirmCommit(unit, await writer.SetPasswordAsync(unit, User, request, HttpContext.TraceIdentifier, cancellationToken));

    [HttpPost("Delete"), AdminJsonRequest]
    public async Task<ActionResult<ServiceResponse>> Delete(IUnitOfWork unit, AdminUserDeleteRequest request,
        [FromServices] AdministrationUserWriter writer, CancellationToken cancellationToken) =>
        ConfirmCommit(unit, await writer.DeleteAsync(unit, User, request, HttpContext.TraceIdentifier, cancellationToken));
}
