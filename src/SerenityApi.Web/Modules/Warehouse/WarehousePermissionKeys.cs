namespace SerenityApi.Warehouse;

[NestedPermissionKeys]
[DisplayText("Warehouse")]
public static class WarehousePermissionKeys
{
    [DescriptionText("Read warehouses")]
    public const string Read = "Warehouse:Read";

    public const string Create = "Warehouse:Create";
    public const string Update = "Warehouse:Update";
    public const string Delete = "Warehouse:Delete";
}
