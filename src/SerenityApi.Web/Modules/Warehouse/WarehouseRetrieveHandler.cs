using SerenityApi.Authentication;

namespace SerenityApi.Warehouse;

public sealed class WarehouseRetrieveHandler(IRequestContext context, IHttpContextAccessor httpContext)
    : RetrieveRequestHandlerAsync<WarehouseRow, RetrieveRequest, RetrieveResponse<WarehouseRow>>(context)
{
    protected override async Task PrepareQueryAsync(SqlQuery query, CancellationToken cancellationToken = default)
    {
        await base.PrepareQueryAsync(query, cancellationToken);
        WarehouseReadScope.Apply(query, User, httpContext.HttpContext?.Features.Get<ITenantContext>());
    }

    protected override bool AllowSelectField(Field field) =>
        WarehouseRequestFields.CanRead(field.PublicName) && base.AllowSelectField(field);
}
