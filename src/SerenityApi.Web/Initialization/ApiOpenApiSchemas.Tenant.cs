using System.Text.Json.Nodes;

namespace SerenityApi.Initialization;

internal static partial class ApiOpenApiSchemas
{
    internal static JsonObject CreateTenant(IEnumerable<string> roots)
    {
        var all = Create();
        all["TenantContextResponse"] = TenantObject(("TenantId", NonEmptyUuid()), ("UserId", Int32(1)));
        all["TenantOption"] = TenantObject(("TenantId", NonEmptyUuid()), ("Name", Text(maxLength: 200)));
        all["TenantMeResponse"] = TenantObject(("Subject", Text()), ("DisplayName", Text()), ("ActiveTenantId", NonEmptyUuid()),
            ("TenantRevision", Revision()), ("MembershipRevision", Revision()), ("PermissionRevision", Revision()),
            ("Tenants", ArrayOf(Ref("TenantOption"))), ("Permissions", ArrayOf(Text())), ("Operations", ArrayOf(Text())));
        all["TenantAdminPage"] = Object(("Skip", Int32(0)), ("Take", Nullable(Int32(1, 200))));
        all["TenantRoleItem"] = TenantObject(("RoleId", NonEmptyUuid()), ("RoleName", Text(maxLength: 100)));
        all["TenantRolePage"] = TenantObject(("Entities", ArrayOf(Ref("TenantRoleItem"), 200)), ("More", Boolean()));
        all["TenantRoleLookupRequest"] = Object(("Search", Nullable(Text(maxLength: 100))), ("Skip", PageSkip()), ("Take", PageTake()));
        all["TenantRoleLookupResponse"] = TenantObject(("Entities", ArrayOf(Ref("TenantRoleItem"), 200)),
            ("Skip", Int32(0)), ("Take", Int32(1, 200)), ("More", Boolean()));
        all["TenantRoleReferenceRequest"] = Object(("KnownRevision", Nullable(TenantReferenceRevision())));
        all["TenantRoleReferenceResponse"] = TenantObject(("Revision", TenantReferenceRevision()), ("Unchanged", Boolean()),
            ("Entities", ArrayOf(Ref("TenantRoleItem"), 500)));
        all["TenantRoleCreate"] = TenantObject(("RoleName", Text(maxLength: 100)));
        all["TenantRolePermissionsSet"] = TenantObject(("RoleId", NonEmptyUuid()), ("PermissionKeys", Unique(ArrayOf(TenantGrantKey(), 4))));
        all["TenantMemberItem"] = TenantObject(("UserId", Int32(1)), ("DisplayName", Text()), ("IsActive", Boolean()));
        all["TenantMemberPage"] = TenantObject(("Entities", ArrayOf(Ref("TenantMemberItem"), 200)), ("More", Boolean()));
        all["TenantMemberRolesSet"] = TenantObject(("UserId", Int32(1)), ("RoleIds", Unique(ArrayOf(NonEmptyUuid(), 128))));
        all["TenantMemberPermissionsSet"] = TenantObject(("UserId", Int32(1)), ("Permissions", ArrayOf(Ref("TenantPermissionAssignment"), 4)));
        all["TenantPermissionAssignment"] = TenantObject(("PermissionKey", TenantGrantKey()), ("Granted", Boolean()));
        all["TenantMemberActiveSet"] = TenantObject(("UserId", Int32(1)), ("IsActive", Boolean()));

        var models = new JsonObject();
        foreach (var root in roots.Append("ServiceFailure"))
            Include(root);
        return models;

        void Include(string name)
        {
            if (models.ContainsKey(name))
                return;
            var model = all[name] ?? throw new InvalidOperationException($"Tenant schema '{name}' is missing.");
            models.Add(name, model.DeepClone());
            foreach (var reference in References(model))
                Include(reference);
        }
    }

    private static IEnumerable<string> References(JsonNode? node) => node switch
    {
        JsonObject obj when obj["$ref"] is JsonValue reference => [reference.GetValue<string>().Split('/')[^1]],
        JsonObject obj => obj.SelectMany(property => References(property.Value)),
        JsonArray list => list.SelectMany(References),
        _ => []
    };

    private static JsonObject TenantObject(params (string Name, JsonObject Schema)[] fields) =>
        Require(Object(fields), fields.Select(field => field.Name).ToArray());

    private static JsonObject Revision() => new() { ["type"] = "integer", ["format"] = "int64", ["minimum"] = 0 };

    private static JsonObject TenantReferenceRevision() => new() { ["type"] = "string", ["pattern"] = "^[0-9A-Fa-f]{64}$" };

    private static JsonObject TenantGrantKey() => new()
    {
        ["type"] = "string",
        ["enum"] = new JsonArray("Warehouse:Read", "Warehouse:Create", "Warehouse:Update", "Warehouse:Delete")
    };
}
