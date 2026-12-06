using Microsoft.AspNetCore.Mvc.Filters;
using SerenityApi.Authentication;

namespace SerenityApi.Warehouse;

public abstract class WarehouseMutationEndpoint : ServiceEndpoint
{
    private bool awaitingWriteCommit;
    private bool writeCommitted;

    private protected async Task<ActionResult<WarehouseSaveResponse>> CreateAsync(IUnitOfWork uow, WarehouseCreateRequest request,
        WarehouseSaveHandler handler, TimeProvider clock, CancellationToken cancellationToken, TenantContext? tenant)
    {
        var entity = (request.Entity ?? throw WarehouseRequestFields.InvalidRequest()).ToRow(creating: true);
        await EnsureWarehouseMutationAsync(uow, clock, tenant, WarehousePermissionKeys.Create, cancellationToken);
        return ConfirmWrite(uow, await handler.CreateAsync(uow,
            new SaveRequest<WarehouseRow> { Entity = entity }, cancellationToken));
    }

    private protected async Task<ActionResult<WarehouseSaveResponse>> UpdateAsync(IUnitOfWork uow, WarehouseUpdateRequest request,
        WarehouseSaveHandler handler, TimeProvider clock, CancellationToken cancellationToken, TenantContext? tenant)
    {
        var id = ParseWriteId(request.EntityId);
        var entity = (request.Entity ?? throw WarehouseRequestFields.InvalidRequest()).ToRow(creating: false);
        entity.Version = ParseWriteId(request.Version);
        await EnsureWarehouseMutationAsync(uow, clock, tenant, WarehousePermissionKeys.Update, cancellationToken);
        return ConfirmWrite(uow, await handler.UpdateAsync(uow,
            new SaveRequest<WarehouseRow> { EntityId = id, Entity = entity }, cancellationToken));
    }

    private protected async Task<ActionResult<ServiceResponse>> DeleteAsync(IUnitOfWork uow, WarehouseDeleteRequest request,
        WarehouseDeleteHandler handler, TimeProvider clock, CancellationToken cancellationToken, TenantContext? tenant)
    {
        var delete = new WarehouseDeleteVersionRequest
        {
            EntityId = ParseWriteId(request.EntityId),
            Version = ParseWriteId(request.Version)
        };
        await EnsureWarehouseMutationAsync(uow, clock, tenant, WarehousePermissionKeys.Delete, cancellationToken);
        await handler.DeleteAsync(uow, delete, cancellationToken);
        return ConfirmWrite(uow, new ServiceResponse());
    }

    private async Task EnsureWarehouseMutationAsync(IUnitOfWork unitOfWork, TimeProvider clock, TenantContext? tenant,
        string permission, CancellationToken cancellationToken)
    {
        unitOfWork.Connection.SetCommandTimeout(WarehouseEndpoint.QueryTimeoutSeconds);
        await ApiTransactionGuard.EnsureAsync(unitOfWork, User, clock, cancellationToken, tenant);
        if (tenant is null)
        {
            if (await TenantWarehouseCutover.RequiresTenantWritesAsync(unitOfWork.Connection, cancellationToken))
                throw new SecurityAuthorityUnavailableException(new InvalidOperationException("Warehouse requires the tenant cutover profile."));
            return;
        }

        await TenantPermissions.RequireAsync(unitOfWork.Connection, tenant, WarehousePermissionKeys.Read, cancellationToken);
        await TenantPermissions.RequireAsync(unitOfWork.Connection, tenant, permission, cancellationToken);
        if (!await TenantWarehouseCutover.IsReadyAsync(unitOfWork.Connection, cancellationToken))
            throw new SecurityAuthorityUnavailableException(new InvalidOperationException("Warehouse tenant schema is not ready."));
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
