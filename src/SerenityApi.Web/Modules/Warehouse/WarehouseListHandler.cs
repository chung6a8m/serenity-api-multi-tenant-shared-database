using SerenityApi.Authentication;

namespace SerenityApi.Warehouse;

public sealed class WarehouseListHandler(IRequestContext context, IHttpContextAccessor httpContext)
    : ListRequestHandlerAsync<WarehouseRow, ListRequest, ListResponse<WarehouseRow>>(context)
{
    protected override RequestHandlerSettings GetHandlerSettings() => base.GetHandlerSettings().With(settings =>
    {
        settings.DefaultPageSize = 50;
        settings.MaxPageSize = 200;
    });

    protected override async Task ApplyFiltersAsync(SqlQuery query, CancellationToken cancellationToken = default)
    {
        await base.ApplyFiltersAsync(query, cancellationToken);
        WarehouseReadScope.Apply(query, User, httpContext.HttpContext?.Features.Get<ITenantContext>());
    }

    protected override IEnumerable<Field> GetQuickSearchFields(string? containsField)
    {
        var fields = base.GetQuickSearchFields(containsField);
        return Request is WarehouseLookupListRequest
            ? fields.Where(field => field.PublicName is nameof(WarehouseRow.Code) or nameof(WarehouseRow.Name))
            : fields;
    }

    protected override bool AllowSelectField(Field field) =>
        WarehouseRequestFields.CanRead(field.PublicName) && base.AllowSelectField(field);
}
