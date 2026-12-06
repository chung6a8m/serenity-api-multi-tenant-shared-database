namespace SerenityApi.Administration;

public sealed record AdminPermissionTreeRequest;

public sealed record AdminPermissionTreeNode(string Key, string Title, bool IsGroup, bool CanGrant,
    string[] Implies, AdminPermissionTreeNode[] Children);

public sealed record AdminPermissionTreeResponse(AdminPermissionTreeNode[] Roots);
