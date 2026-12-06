namespace SerenityApi.Warehouse;

public sealed class WarehouseRetrieveHandler(IRequestContext context)
    : RetrieveRequestHandlerAsync<WarehouseRow, RetrieveRequest, RetrieveResponse<WarehouseRow>>(context)
{
    protected override async Task PrepareQueryAsync(SqlQuery query, CancellationToken cancellationToken = default)
    {
        await base.PrepareQueryAsync(query, cancellationToken);
        WarehouseReadScope.Apply(query, User);
    }

    protected override bool AllowSelectField(Field field) =>
        WarehouseRequestFields.CanRead(field.PublicName) && base.AllowSelectField(field);
}
