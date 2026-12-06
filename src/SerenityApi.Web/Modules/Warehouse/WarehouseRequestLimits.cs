namespace SerenityApi.Warehouse;

internal sealed class WarehouseRequestLimits
{
    public int MaxJsonBodyBytes { get; set; } = 16 * 1024;
}
