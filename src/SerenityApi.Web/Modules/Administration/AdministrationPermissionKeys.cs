namespace SerenityApi.Administration;

[NestedPermissionKeys]
[DisplayText("Administration")]
public class PermissionKeys
{
    [DescriptionText("User, Role Management and Permissions")]
    public const string Security = "Administration:Security";

    [DescriptionText("Manage credentials for other users")]
    public const string Credentials = "Administration:Credentials";

    [DescriptionText("Languages and Translations")]
    public const string Translation = "Administration:Translation";
}
