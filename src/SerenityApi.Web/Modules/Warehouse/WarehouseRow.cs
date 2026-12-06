namespace SerenityApi.Warehouse;

[DefaultConnection, TableName("Warehouses")]
[DisplayText("Warehouses"), InstanceName("Warehouse")]
[ReadPermission(WarehousePermissionKeys.Read), InsertPermission(WarehousePermissionKeys.Create),
    UpdatePermission(WarehousePermissionKeys.Update), DeletePermission(WarehousePermissionKeys.Delete)]
public sealed class WarehouseRow : Row<WarehouseRow.RowFields>, IIdRow, INameRow, IConcurrencyVersionRow
{
    [DisplayText("Warehouse Id"), PrimaryKey, NotNull, IdProperty, Insertable(false), Updatable(false)]
    public Guid? WarehouseId { get => fields.WarehouseId[this]; set => fields.WarehouseId[this] = value; }

    [DisplayText("Code"), Size(32), NotNull, QuickSearch]
    public string? Code { get => fields.Code[this]; set => fields.Code[this] = value; }

    [DisplayText("Name"), Size(256), NotNull, QuickSearch, NameProperty]
    public string? Name { get => fields.Name[this]; set => fields.Name[this] = value; }

    [DisplayText("Note"), Size(1000), SetFieldFlags(FieldFlags.None, FieldFlags.Trim)]
    public string? Note { get => fields.Note[this]; set => fields.Note[this] = value; }

    [NotNull]
    public bool? IsActive { get => fields.IsActive[this]; set => fields.IsActive[this] = value; }

    [NotNull, Insertable(false), Updatable(false)]
    public Guid? Version { get => fields.Version[this]; set => fields.Version[this] = value; }

    Field IConcurrencyVersionRow.ConcurrencyVersionField => fields.Version;

    [Insertable(false), Updatable(false), MinSelectLevel(SelectLevel.Never)]
    internal Guid? TenantId { get => fields.TenantId[this]; set => fields.TenantId[this] = value; }

    [Insertable(false), Updatable(false), MinSelectLevel(SelectLevel.Never)]
    internal int? ReadOwnerUserId { get => fields.ReadOwnerUserId[this]; set => fields.ReadOwnerUserId[this] = value; }

    [Insertable(false), Updatable(false), MinSelectLevel(SelectLevel.Never)]
    internal DateTime? CreatedAtUtc { get => fields.CreatedAtUtc[this]; set => fields.CreatedAtUtc[this] = value; }

    [Insertable(false), Updatable(false), MinSelectLevel(SelectLevel.Never)]
    internal int? CreatedByUserId { get => fields.CreatedByUserId[this]; set => fields.CreatedByUserId[this] = value; }

    [Insertable(false), Updatable(false), MinSelectLevel(SelectLevel.Never)]
    internal DateTime? UpdatedAtUtc { get => fields.UpdatedAtUtc[this]; set => fields.UpdatedAtUtc[this] = value; }

    [Insertable(false), Updatable(false), MinSelectLevel(SelectLevel.Never)]
    internal int? UpdatedByUserId { get => fields.UpdatedByUserId[this]; set => fields.UpdatedByUserId[this] = value; }

    public class RowFields : RowFieldsBase
    {
        public GuidField WarehouseId = null!;
        public StringField Code = null!;
        public StringField Name = null!;
        public StringField Note = null!;
        public BooleanField IsActive = null!;
        public GuidField Version = null!;
        public GuidField TenantId = null!;
        public Int32Field ReadOwnerUserId = null!;
        public DateTimeField CreatedAtUtc = null!;
        public Int32Field CreatedByUserId = null!;
        public DateTimeField UpdatedAtUtc = null!;
        public Int32Field UpdatedByUserId = null!;
    }
}
