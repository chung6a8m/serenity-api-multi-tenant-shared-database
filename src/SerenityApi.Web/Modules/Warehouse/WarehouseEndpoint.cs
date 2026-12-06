using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using SerenityApi.Authentication;
using SerenityApi.Initialization;
using SerenityApi.Lookups;
using System.Data;

namespace SerenityApi.Warehouse;

[Route("api/v1/Warehouse/[action]")]
[ApiExplorerSettings(GroupName = "warehouse-proof", IgnoreApi = false)]
[EnableCors(ProofAuthentication.WebProbeCorsPolicy)]
[DefaultConnection]
[Authorize(Policy = ReadPolicy)]
[IgnoreAntiforgeryToken]
[ServiceAuthorize(typeof(WarehouseRow))]
[ApiServiceErrors]
public sealed class WarehouseEndpoint : WarehouseMutationEndpoint
{
    internal const string ReadPolicy = "WarehouseRead";
    internal const string WritePolicy = "WarehouseWrite";
    internal const int QueryTimeoutSeconds = 5;

    [HttpPost]
    [WarehouseJsonRequest]
    public async Task<ActionResult<ListResponse<WarehouseRow>>> List(IDbConnection connection, WarehouseListRequest request,
        [FromServices] WarehouseListHandler handler, CancellationToken cancellationToken)
    {
        connection.SetCommandTimeout(QueryTimeoutSeconds);
        return new Result<ListResponse<WarehouseRow>>(await handler.ListAsync(connection, request.ToListRequest(), cancellationToken));
    }

    [HttpPost]
    [WarehouseJsonRequest]
    public async Task<ActionResult<RetrieveResponse<WarehouseRow>>> Retrieve(IDbConnection connection,
        WarehouseRetrieveRequest request, [FromServices] WarehouseRetrieveHandler handler, CancellationToken cancellationToken)
    {
        connection.SetCommandTimeout(QueryTimeoutSeconds);
        return new Result<RetrieveResponse<WarehouseRow>>(await handler.RetrieveAsync(connection, request.ToRetrieveRequest(), cancellationToken));
    }

    [HttpPost]
    [WarehouseJsonRequest]
    public async Task<ActionResult<WarehouseLookupResponse>> Lookup(IDbConnection connection,
        WarehouseLookupRequest request, [FromServices] WarehouseLookupSource source, CancellationToken cancellationToken)
    {
        var page = await LookupExecutor.ReadAsync<WarehouseLookupItem>(source, connection, request.Search, request.Skip,
            request.Take, int.MaxValue, WarehouseRequestFields.InvalidRequest, cancellationToken);
        return new Result<WarehouseLookupResponse>(new(page.Entities, page.Skip, page.Take, page.More));
    }

    [HttpPost, WarehouseJsonRequest, Authorize(Policy = WritePolicy), ServiceAuthorize(WarehousePermissionKeys.Create, Override = false)]
    public Task<ActionResult<WarehouseSaveResponse>> Create(IUnitOfWork uow, WarehouseCreateRequest request,
        [FromServices] WarehouseSaveHandler handler, [FromServices] TimeProvider clock, CancellationToken cancellationToken) =>
        CreateAsync(uow, request, handler, clock, cancellationToken, tenant: null);

    [HttpPost, WarehouseJsonRequest, Authorize(Policy = WritePolicy), ServiceAuthorize(WarehousePermissionKeys.Update, Override = false)]
    public Task<ActionResult<WarehouseSaveResponse>> Update(IUnitOfWork uow, WarehouseUpdateRequest request,
        [FromServices] WarehouseSaveHandler handler, [FromServices] TimeProvider clock, CancellationToken cancellationToken) =>
        UpdateAsync(uow, request, handler, clock, cancellationToken, tenant: null);

    [HttpPost, WarehouseJsonRequest, Authorize(Policy = WritePolicy), ServiceAuthorize(WarehousePermissionKeys.Delete, Override = false)]
    public Task<ActionResult<ServiceResponse>> Delete(IUnitOfWork uow, WarehouseDeleteRequest request,
        [FromServices] WarehouseDeleteHandler handler, [FromServices] TimeProvider clock, CancellationToken cancellationToken) =>
        DeleteAsync(uow, request, handler, clock, cancellationToken, tenant: null);
}
