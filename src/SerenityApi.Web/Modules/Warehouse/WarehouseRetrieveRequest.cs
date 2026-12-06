namespace SerenityApi.Warehouse;

public sealed class WarehouseRetrieveRequest
{
    public string? EntityId { get; set; }
    public string[]? IncludeColumns { get; set; }
    public string[]? ExcludeColumns { get; set; }

    internal RetrieveRequest ToRetrieveRequest() => new()
    {
        EntityId = WarehouseRequestFields.ParseId(EntityId),
        IncludeColumns = WarehouseRequestFields.ParseColumns(IncludeColumns),
        ExcludeColumns = WarehouseRequestFields.ParseColumns(ExcludeColumns, excluding: true)
    };
}
