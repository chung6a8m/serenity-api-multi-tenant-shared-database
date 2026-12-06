using SerenityApi.Migrations.DefaultDB;
using System.Data;

namespace SerenityApi.Warehouse;

internal static class TenantWarehouseCutover
{
    internal const string Setting = "Warehouse:EnableTenantCutover";

    internal static async Task<bool> RequiresTenantWritesAsync(IDbConnection connection, CancellationToken cancellationToken) =>
        (await SqlMapper.QueryAsync<int>(connection, """
            SELECT CASE WHEN COLUMNPROPERTY(OBJECT_ID(N'dbo.Warehouses'), N'TenantId', 'AllowsNull') = 0 THEN 1 ELSE 0 END;
            """, cancellationToken: cancellationToken)).Single() == 1;

    internal static async Task<bool> IsReadyAsync(IDbConnection connection, CancellationToken cancellationToken) =>
        (await SqlMapper.QueryAsync<int>(connection, """
            SELECT COUNT(*) FROM dbo.VersionInfo WHERE Version IN (@cutoverVersion, @lookupVersion)
              AND COLUMNPROPERTY(OBJECT_ID(N'dbo.Warehouses'), N'TenantId', 'AllowsNull') = 0
              AND EXISTS (SELECT 1 FROM sys.foreign_keys WHERE object_id = OBJECT_ID(N'dbo.FK_Warehouses_Tenants')
                  AND is_disabled = 0 AND is_not_trusted = 0)
              AND EXISTS (SELECT 1 FROM sys.triggers WHERE object_id = OBJECT_ID(N'dbo.TR_Warehouses_TenantImmutable')
                  AND is_disabled = 0)
              AND EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Warehouses')
                  AND name = N'IX_Warehouses_Tenant_Name' AND is_disabled = 0)
              AND (SELECT COUNT(*) FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Warehouses') AND is_unique = 1
                  AND is_disabled = 0 AND name IN (N'UQ_Warehouses_TenantId_Code', N'UQ_Warehouses_TenantId_WarehouseId')) = 2;
            """, new { cutoverVersion = DefaultDB_20261206_1500_WarehouseTenantCutover.Version,
                lookupVersion = DefaultDB_20261206_1700_WarehouseTenantLookupIndex.Version },
            cancellationToken: cancellationToken)).Single() == 2;

    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class MutationAttribute : Attribute { }
}
