using System.Data;
using System.Security.Claims;
using SerenityApi.Authentication;

namespace SerenityApi.Warehouse;

internal static class WarehouseWriteScope
{
    internal static async Task LockAsync(IDbConnection connection, WarehouseRow row, object id, ClaimsPrincipal? user,
        ITextLocalizer localizer, CancellationToken cancellationToken, ITenantContext? tenant)
    {
        // Keep the scope decision stable through the native update/delete and transaction commit.
        var query = new SqlQuery().Dialect(connection.GetDialect())
            .From(((IRow)row).Table, Alias.T0.WithTableHint("UPDLOCK", "HOLDLOCK"))
            .Select("1")
            .WhereEqual(row.GetIdField(), id);
        WarehouseReadScope.Apply(query, user, tenant);
        if (await SqlHelper.ExecuteScalarAsync(connection, query, cancellationToken: cancellationToken) is null)
            throw DataValidation.EntityNotFoundError(row, id, localizer);
    }

    internal static ValidationError VersionConflict() => new("WarehouseVersionConflict", nameof(WarehouseRow.Version),
        "The warehouse changed. Read its current version before submitting a new edit.");
}
