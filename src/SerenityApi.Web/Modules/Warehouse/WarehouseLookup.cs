using SerenityApi.Lookups;
using System.Data;

namespace SerenityApi.Warehouse;

public sealed class WarehouseLookupRequest
{
    public string? Search { get; init; }
    public int? Skip { get; init; }
    public int? Take { get; init; }
}

public sealed record WarehouseLookupItem(Guid WarehouseId, string Name);

public sealed record WarehouseLookupResponse(WarehouseLookupItem[] Entities, int Skip, int Take, bool More);

internal sealed class WarehouseLookupListRequest : ListRequest { }

public sealed class WarehouseLookupSource(WarehouseListHandler handler) : ILookupSource<WarehouseLookupItem>
{
    async Task<LookupPage<WarehouseLookupItem>> ILookupSource<WarehouseLookupItem>.ReadAsync(
        IDbConnection connection, LookupQuery query, CancellationToken cancellationToken)
    {
        connection.SetCommandTimeout(WarehouseEndpoint.QueryTimeoutSeconds);
        IRow row = new WarehouseRow();
        var name = row.NameField!.PublicName;
        var id = row.IdField!.PublicName;
        var page = await handler.ListAsync(connection, new WarehouseLookupListRequest
        {
            ContainsText = query.Search,
            Skip = query.Skip,
            Take = query.Take,
            Sort = [new(name, false), new(id, false)],
            ColumnSelection = ColumnSelection.IdOnly,
            IncludeColumns = [nameof(WarehouseRow.Name)],
            IncludeMore = true,
            ExcludeTotalCount = true
        }, cancellationToken);
        var items = page.Entities.Select(row => new WarehouseLookupItem(row.WarehouseId!.Value, row.Name!)).ToArray();
        return new(items, page.Skip, page.Take, page.More == true);
    }
}
