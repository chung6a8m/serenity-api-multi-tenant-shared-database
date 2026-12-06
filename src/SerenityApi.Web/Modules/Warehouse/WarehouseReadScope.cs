using System.Globalization;
using System.Security.Claims;
using SerenityApi.Authentication;

namespace SerenityApi.Warehouse;

internal static class WarehouseReadScope
{
    internal static void Apply(SqlQuery query, ClaimsPrincipal? user, ITenantContext? tenant = null)
    {
        // This column is deliberately absent from all client request contracts.
        var owner = new Criteria("T0.[ReadOwnerUserId]");
        query.Where(owner.IsNull() | owner == GetUserId(user));
        var partition = new Criteria("T0.[TenantId]");
        query.Where(tenant is null ? partition.IsNull() : partition == tenant.TenantId);
    }

    internal static int GetUserId(ClaimsPrincipal? user)
    {
        if (!int.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None,
                CultureInfo.InvariantCulture, out var userId) || userId <= 0)
            throw new ValidationError("AccessDenied", null, "The bearer token does not grant access.");

        return userId;
    }
}
