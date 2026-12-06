using Microsoft.Extensions.Options;
using SerenityApi.Initialization;

namespace SerenityApi.Warehouse;

internal sealed class WarehouseJsonRequestAttribute : BoundedJsonRequestAttribute
{
    protected override int GetLimit(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<WarehouseRequestLimits>>().Value.MaxJsonBodyBytes;
}
