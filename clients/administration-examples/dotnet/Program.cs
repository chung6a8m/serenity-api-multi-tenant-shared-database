using System.Net;
using SerenityApi.Sdk;

var stage = "read managed profile";
try
{
    var authority = new Uri(Setting("SAPI_CONSUMER_AUTHORITY"));
    var profile = new ClientProfile(authority, "admin-reader", ["administration.read", "administration.write"],
        new Uri("http://127.0.0.1/callback"), ClientCallbackKind.Native);
    var username = Setting("SAPI_CONSUMER_USERNAME");
    var password = Setting("SAPI_CONSUMER_PASSWORD");
    using var transport = new ApiTransport(profile.Authority,
        _ => ValueTask.FromResult(Setting("SAPI_CONSUMER_ADMIN_BEARER")), TimeSpan.FromSeconds(15));
    var admin = new ApiClient(transport);
    Require((await admin.GetMeAsync()).Operations.Contains("AdminUserCreate"), "Admin capability was absent.");

    stage = "create and update user";
    var created = await admin.AdminUserCreateAsync(new()
    {
        Username = username, DisplayName = "Packaged .NET reader", InitialPassword = password
    });
    var updated = await admin.AdminUserUpdateAsync(new()
    {
        UserId = created.UserId, Version = created.Version,
        Entity = new AdminUserPatch { DisplayName = "Updated .NET reader", Email = new Optional<string?>(null) }
    });
    var user = await admin.AdminUserRetrieveAsync(new() { UserId = updated.UserId });
    Require(user.Entity.DisplayName == "Updated .NET reader" && user.Entity.Email is null, "Sparse user fields were not preserved.");

    stage = "role and membership";
    var role = await admin.AdminRoleCreateAsync(new() { RoleName = username });
    var renamed = await admin.AdminRoleUpdateAsync(new()
    {
        RoleId = role.RoleId, Version = role.Version, Entity = new AdminRolePatch { RoleName = username + "-renamed" }
    });
    var grant = await admin.AdminRolePermissionUpdateAsync(new()
    {
        RoleId = role.RoleId, Version = renamed.Version, PermissionKeys = ["Warehouse:Read"]
    });
    var membership = await admin.AdminUserRoleUpdateAsync(new()
    {
        UserId = created.UserId, Version = updated.Version, RoleIds = [role.RoleId]
    });
    await Denied(HttpStatusCode.Conflict, () => admin.AdminUserRoleUpdateAsync(new()
    {
        UserId = created.UserId, Version = updated.Version, RoleIds = []
    }));

    stage = "typed role lookup";
    var roleLookup = await admin.AdminRoleLookupAsync(new() { Search = $" {username}-renamed ", Take = 1 });
    var option = roleLookup.Entities.Single();
    Require(option.RoleId == role.RoleId && option.RoleName == username + "-renamed" &&
        roleLookup.Skip == 0 && roleLookup.Take == 1 && !roleLookup.More, "Role lookup did not match the renamed role.");
    await Denied(HttpStatusCode.BadRequest, () => admin.AdminRoleLookupAsync(new() { Skip = int.MaxValue }));

    stage = "role reference revalidation";
    Require((await admin.GetMeAsync()).Operations.Contains("AdminRoleReference"), "Role reference capability was absent.");
    var reference = await admin.AdminRoleReferenceAsync(new());
    Require(!reference.Unchanged && reference.Entities.Any(row => row.RoleId == role.RoleId &&
        row.RoleName == username + "-renamed"), "Role reference did not return the renamed role.");
    var matching = await admin.AdminRoleReferenceAsync(new() { KnownRevision = reference.Revision });
    Require(matching.Unchanged && matching.Revision == reference.Revision && matching.Entities.Length == 0,
        "Role reference revalidation did not match.");
    var referenceCache = new RoleReferenceCache(admin);
    Require((await referenceCache.GetAsync()).Any(row => row.RoleId == role.RoleId), "Packaged role reference helper failed.");

    stage = "permission catalog and role association";
    var catalog = await admin.AdminPermissionTreeAsync(new());
    var warehouse = catalog.Roots.Single(node => node.Key == "Warehouse:");
    Require(warehouse.IsGroup && !warehouse.CanGrant && warehouse.Children.Any(node =>
        node.Key == "Warehouse:Read" && !node.IsGroup && node.Children.Length == 0),
        "Warehouse permission was missing from the catalog.");
    var rolePermissions = await admin.AdminRolePermissionListAsync(new() { RoleId = role.RoleId });
    Require(rolePermissions.Version == grant.Version && rolePermissions.PermissionKeys.SequenceEqual(["Warehouse:Read"]),
        "Complete role association did not match the stored grant.");

    stage = "reader authorization";
    Console.WriteLine($"TARGET {created.UserId}");
    var token = await Console.In.ReadLineAsync() ?? throw new InvalidOperationException("Bearer input closed.");
    using var targetTransport = new ApiTransport(authority, _ => ValueTask.FromResult(token), TimeSpan.FromSeconds(15));
    var target = new ApiClient(targetTransport);
    Require((await target.GetMeAsync()).Operations.Contains("WarehouseList"), "Inherited role capability was absent.");
    await target.WarehouseListAsync(new() { Take = 1 });
    var warehouseLookup = await target.WarehouseLookupAsync(new() { Take = 1 });
    Require(warehouseLookup.Take == 1 && warehouseLookup.Entities.Single().WarehouseId != Guid.Empty,
        "Warehouse lookup did not return a typed option.");
    await Denied(HttpStatusCode.Forbidden, () => target.AdminRoleLookupAsync(new()));
    await Denied(HttpStatusCode.Forbidden, () => target.AdminRoleReferenceAsync(new() { KnownRevision = reference.Revision }));
    await Denied(HttpStatusCode.Forbidden, () => target.AdminPermissionTreeAsync(new()));
    await Denied(HttpStatusCode.Forbidden, () => target.AdminUserListAsync(new()));

    stage = "same-token deny and inherit";
    var denied = await admin.AdminUserPermissionUpdateAsync(new()
    {
        UserId = created.UserId, Version = membership.Version,
        Permissions = [new AdminPermissionOverride { PermissionKey = "Warehouse:Read", Granted = false }]
    });
    Require(!(await target.GetMeAsync()).Operations.Contains("WarehouseList"), "Direct deny did not take effect.");
    await Denied(HttpStatusCode.Forbidden, () => target.WarehouseListAsync(new()));
    var restored = await admin.AdminUserPermissionUpdateAsync(new()
    {
        UserId = created.UserId, Version = denied.Version, Permissions = []
    });
    Require((await target.GetMeAsync()).Operations.Contains("WarehouseList"), "Inherit did not restore the capability.");

    stage = "revoke and cleanup";
    await target.RevokeAllSessionsAsync(new());
    await Denied(HttpStatusCode.Unauthorized, () => target.GetMeAsync());
    var removal = await admin.AdminUserRoleUpdateAsync(new()
    {
        UserId = created.UserId, Version = restored.Version, RoleIds = []
    });
    await admin.AdminRoleDeleteAsync(new() { RoleId = grant.RoleId, Version = grant.Version });
    await admin.AdminUserDeleteAsync(new() { UserId = removal.UserId, Version = removal.Version });
    Console.WriteLine("PASS");
    return 0;
}
catch (Exception error)
{
    var detail = error is ApiError api ? $" HTTP {(int)api.Status}" : $" {error.GetType().Name}";
    Console.Error.WriteLine($".NET consumer failed at {stage}{detail}");
    return 1;
}

static string Setting(string name) =>
    Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException("Missing consumer configuration.");

static void Require(bool result, string message)
{
    if (!result)
        throw new InvalidOperationException(message);
}

static async Task Denied(HttpStatusCode status, Func<Task> command)
{
    try
    {
        await command();
    }
    catch (ApiError error) when (error.Status == status)
    {
        return;
    }
    throw new InvalidOperationException("Expected a typed API error.");
}
