using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using SerenityApi.Authentication;
using SerenityApi.Initialization;
using SerenityApi.Lookups;

namespace SerenityApi.Warehouse;

[Route("api/v2/Warehouse/[action]")]
[ApiExplorerSettings(IgnoreApi = true)]
[EnableCors(ProofAuthentication.WebProbeCorsPolicy)]
[DefaultConnection]
[Authorize(Policy = TenantProof.Policy)]
[TenantProof.TenantProofEndpoint]
[IgnoreAntiforgeryToken]
[ServiceAuthorize(typeof(WarehouseRow))]
[ApiServiceErrors]
public sealed class TenantWarehouseEndpoint(ITenantContext tenant, TimeProvider clock) : WarehouseMutationEndpoint
{
    [HttpPost, WarehouseJsonRequest]
    public async Task<ActionResult<ListResponse<WarehouseRow>>> List(IUnitOfWork unitOfWork, WarehouseListRequest request,
        [FromServices] WarehouseListHandler handler, CancellationToken cancellationToken)
    {
        await EnsureTenantAccessAsync(unitOfWork, cancellationToken);
        return new Result<ListResponse<WarehouseRow>>(await handler.ListAsync(unitOfWork.Connection, request.ToListRequest(), cancellationToken));
    }

    [HttpPost, WarehouseJsonRequest]
    public async Task<ActionResult<RetrieveResponse<WarehouseRow>>> Retrieve(IUnitOfWork unitOfWork,
        WarehouseRetrieveRequest request, [FromServices] WarehouseRetrieveHandler handler, CancellationToken cancellationToken)
    {
        await EnsureTenantAccessAsync(unitOfWork, cancellationToken);
        return new Result<RetrieveResponse<WarehouseRow>>(await handler.RetrieveAsync(unitOfWork.Connection, request.ToRetrieveRequest(), cancellationToken));
    }

    [HttpPost, WarehouseJsonRequest]
    public async Task<ActionResult<WarehouseLookupResponse>> Lookup(IUnitOfWork unitOfWork,
        WarehouseLookupRequest request, [FromServices] WarehouseLookupSource source, CancellationToken cancellationToken)
    {
        await EnsureTenantAccessAsync(unitOfWork, cancellationToken);
        var page = await LookupExecutor.ReadAsync<WarehouseLookupItem>(source, unitOfWork.Connection, request.Search, request.Skip,
            request.Take, int.MaxValue, WarehouseRequestFields.InvalidRequest, cancellationToken);
        return new Result<WarehouseLookupResponse>(new(page.Entities, page.Skip, page.Take, page.More));
    }

    [HttpPost, WarehouseJsonRequest, TenantWarehouseCutover.Mutation, ServiceAuthorize(WarehousePermissionKeys.Create, Override = false)]
    public Task<ActionResult<WarehouseSaveResponse>> Create(IUnitOfWork uow, WarehouseCreateRequest request,
        [FromServices] WarehouseSaveHandler handler, CancellationToken cancellationToken) =>
        CreateAsync(uow, request, handler, clock, cancellationToken, ValidatedTenant);

    [HttpPost, WarehouseJsonRequest, TenantWarehouseCutover.Mutation, ServiceAuthorize(WarehousePermissionKeys.Update, Override = false)]
    public Task<ActionResult<WarehouseSaveResponse>> Update(IUnitOfWork uow, WarehouseUpdateRequest request,
        [FromServices] WarehouseSaveHandler handler, CancellationToken cancellationToken) =>
        UpdateAsync(uow, request, handler, clock, cancellationToken, ValidatedTenant);

    [HttpPost, WarehouseJsonRequest, TenantWarehouseCutover.Mutation, ServiceAuthorize(WarehousePermissionKeys.Delete, Override = false)]
    public Task<ActionResult<ServiceResponse>> Delete(IUnitOfWork uow, WarehouseDeleteRequest request,
        [FromServices] WarehouseDeleteHandler handler, CancellationToken cancellationToken) =>
        DeleteAsync(uow, request, handler, clock, cancellationToken, ValidatedTenant);

    private TenantContext ValidatedTenant => tenant as TenantContext
        ?? throw new ValidationError("NotLoggedIn", null, "A valid bearer token is required.");

    private async Task EnsureTenantAccessAsync(IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        unitOfWork.Connection.SetCommandTimeout(WarehouseEndpoint.QueryTimeoutSeconds);
        await ApiTransactionGuard.EnsureAsync(unitOfWork, User, clock, cancellationToken, ValidatedTenant);
        await TenantPermissions.RequireAsync(unitOfWork.Connection, tenant, WarehousePermissionKeys.Read, cancellationToken);
    }
}
