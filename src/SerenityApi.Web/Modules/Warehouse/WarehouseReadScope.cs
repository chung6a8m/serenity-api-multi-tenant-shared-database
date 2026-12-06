using System.Globalization;
using System.Security.Claims;

namespace SerenityApi.Warehouse;

internal static class WarehouseReadScope
{
    internal static void Apply(SqlQuery query, ClaimsPrincipal? user)
    {
        // This column is deliberately absent from all client request contracts.
        var owner = new Criteria("T0.[ReadOwnerUserId]");
        query.Where(owner.IsNull() | owner == GetUserId(user));
    }

    internal static int GetUserId(ClaimsPrincipal? user)
    {
        if (!int.TryParse(user?.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None,
                CultureInfo.InvariantCulture, out var userId) || userId <= 0)
            throw new ValidationError("AccessDenied", null, "The bearer token does not grant access.");

        return userId;
    }
}
