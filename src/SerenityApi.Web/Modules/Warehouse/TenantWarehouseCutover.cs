using SerenityApi.Migrations.DefaultDB;
using System.Data;

namespace SerenityApi.Warehouse;

internal static class TenantWarehouseCutover
{
    internal const string Setting = "Warehouse:EnableTenantCutover";

    internal static async Task<bool> IsReadyAsync(IDbConnection connection, CancellationToken cancellationToken) =>
        (await SqlMapper.QueryAsync<int>(connection, """
            SELECT COUNT(*) FROM dbo.VersionInfo WHERE Version = @version
              AND COLUMNPROPERTY(OBJECT_ID(N'dbo.Warehouses'), N'TenantId', 'AllowsNull') = 0
              AND EXISTS (SELECT 1 FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'dbo.FK_Warehouses_Tenants')
                  AND is_disabled = 0 AND is_not_trusted = 0)
              AND EXISTS (SELECT 1 FROM sys.triggers WHERE object_id = OBJECT_ID(N'dbo.TR_Warehouses_TenantImmutable')
                  AND is_disabled = 0);
            """, new { version = DefaultDB_20261206_1500_WarehouseTenantCutover.Version },
            cancellationToken: cancellationToken)).Single() == 1;

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class MutationAttribute : Attribute { }
}
