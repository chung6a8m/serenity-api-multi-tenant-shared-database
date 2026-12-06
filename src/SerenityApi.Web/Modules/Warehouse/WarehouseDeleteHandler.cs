using SerenityApi.Authentication;

namespace SerenityApi.Warehouse;

public sealed class WarehouseDeleteHandler(IRequestContext context, IHttpContextAccessor httpContext)
    : DeleteRequestHandlerAsync<WarehouseRow, WarehouseDeleteVersionRequest, DeleteResponse>(context)
{
    protected override async Task LoadEntityAsync(CancellationToken cancellationToken = default)
    {
        await WarehouseWriteScope.LockAsync(Connection!, Row, Request.EntityId!, User, Localizer, cancellationToken,
            httpContext.HttpContext?.Features.Get<ITenantContext>());
        await base.LoadEntityAsync(cancellationToken);
    }

    protected override async Task ValidateRequestAsync(CancellationToken cancellationToken = default)
    {
        if (Row.Version != Request.Version)
            throw WarehouseWriteScope.VersionConflict();

        await base.ValidateRequestAsync(cancellationToken);
    }
}
