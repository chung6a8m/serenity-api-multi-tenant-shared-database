namespace SerenityApi.Administration;

[DefaultConnection, AdministrationModule, TableName("Roles")]
[DisplayText("Roles"), InstanceName("Role")]
[ReadPermission(PermissionKeys.Security)]
[ModifyPermission(PermissionKeys.Security)]
[LookupScript]
public sealed class RoleRow : Row<RoleRow.RowFields>, IIdRow, INameRow
{
    [DisplayText("Role Id"), Identity, ForeignKey("Roles", "RoleId"), LeftJoin("jRole"), IdProperty]
    public int? RoleId { get => fields.RoleId[this]; set => fields.RoleId[this] = value; }

    [DisplayText("Role Name"), Size(100), NotNull, QuickSearch, NameProperty]
    public string? RoleName { get => fields.RoleName[this]; set => fields.RoleName[this] = value; }

    [NotNull, Insertable(false), Updatable(false), MinSelectLevel(SelectLevel.Never)]
    public Guid? Version { get => fields.Version[this]; set => fields.Version[this] = value; }

    public class RowFields : RowFieldsBase
    {

        public GuidField Version = null!;        public Int32Field RoleId = null!;
        public StringField RoleName = null!;
    }
}