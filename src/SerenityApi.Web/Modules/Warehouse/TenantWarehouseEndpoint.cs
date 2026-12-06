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
public sealed class TenantWarehouseEndpoint(ITenantContext tenant, TimeProvider clock) : ServiceEndpoint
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

    private Task EnsureTenantAccessAsync(IUnitOfWork unitOfWork, CancellationToken cancellationToken)
    {
        unitOfWork.Connection.SetCommandTimeout(WarehouseEndpoint.QueryTimeoutSeconds);
        if (tenant is not TenantContext validated)
            throw new ValidationError("NotLoggedIn", null, "A valid bearer token is required.");

        return ApiTransactionGuard.EnsureAsync(unitOfWork, User, clock, cancellationToken, validated);
    }
}
