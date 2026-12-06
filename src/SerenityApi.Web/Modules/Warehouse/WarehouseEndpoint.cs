using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc.Filters;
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
public sealed class WarehouseEndpoint : ServiceEndpoint
{
    internal const string ReadPolicy = "WarehouseRead";
    internal const string WritePolicy = "WarehouseWrite";
    internal const int QueryTimeoutSeconds = 5;
    private bool awaitingWriteCommit;
    private bool writeCommitted;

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
    public async Task<ActionResult<WarehouseSaveResponse>> Create(IUnitOfWork uow, WarehouseCreateRequest request,
        [FromServices] WarehouseSaveHandler handler, [FromServices] TimeProvider clock, CancellationToken cancellationToken)
    {
        var entity = (request.Entity ?? throw WarehouseRequestFields.InvalidRequest()).ToRow(creating: true);
        uow.Connection.SetCommandTimeout(QueryTimeoutSeconds);
        await ApiTransactionGuard.EnsureAsync(uow, User, clock, cancellationToken);
        return ConfirmWrite(uow, await handler.CreateAsync(uow,
            new SaveRequest<WarehouseRow> { Entity = entity }, cancellationToken));
    }

    [HttpPost, WarehouseJsonRequest, Authorize(Policy = WritePolicy), ServiceAuthorize(WarehousePermissionKeys.Update, Override = false)]
    public async Task<ActionResult<WarehouseSaveResponse>> Update(IUnitOfWork uow, WarehouseUpdateRequest request,
        [FromServices] WarehouseSaveHandler handler, [FromServices] TimeProvider clock, CancellationToken cancellationToken)
    {
        var id = ParseWriteId(request.EntityId);
        var entity = (request.Entity ?? throw WarehouseRequestFields.InvalidRequest()).ToRow(creating: false);
        entity.Version = ParseWriteId(request.Version);
        uow.Connection.SetCommandTimeout(QueryTimeoutSeconds);
        await ApiTransactionGuard.EnsureAsync(uow, User, clock, cancellationToken);
        return ConfirmWrite(uow, await handler.UpdateAsync(uow,
            new SaveRequest<WarehouseRow> { EntityId = id, Entity = entity }, cancellationToken));
    }

    [HttpPost, WarehouseJsonRequest, Authorize(Policy = WritePolicy), ServiceAuthorize(WarehousePermissionKeys.Delete, Override = false)]
    public async Task<ActionResult<ServiceResponse>> Delete(IUnitOfWork uow, WarehouseDeleteRequest request,
        [FromServices] WarehouseDeleteHandler handler, [FromServices] TimeProvider clock, CancellationToken cancellationToken)
    {
        var delete = new WarehouseDeleteVersionRequest
        {
            EntityId = ParseWriteId(request.EntityId),
            Version = ParseWriteId(request.Version)
        };
        uow.Connection.SetCommandTimeout(QueryTimeoutSeconds);
        await ApiTransactionGuard.EnsureAsync(uow, User, clock, cancellationToken);
        await handler.DeleteAsync(uow, delete, cancellationToken);
        return ConfirmWrite(uow, new ServiceResponse());
    }

    private Result<T> ConfirmWrite<T>(IUnitOfWork uow, T response)
    {
        awaitingWriteCommit = true;
        uow.OnCommit += () => writeCommitted = true;
        return new Result<T>(response);
    }

    protected override async Task OnActionExecutedAsync(ActionExecutedContext context)
    {
        await base.OnActionExecutedAsync(context);
        // Serenity can suppress InvalidOperationException from a zombied transaction.
        if (awaitingWriteCommit && context.Exception is null && !writeCommitted)
            throw new InvalidOperationException("The warehouse transaction did not confirm its commit.");
    }

    private static Guid ParseWriteId(string? value)
    {
        var id = WarehouseRequestFields.ParseId(value);
        return id != Guid.Empty ? id : throw WarehouseRequestFields.InvalidRequest();
    }
}
