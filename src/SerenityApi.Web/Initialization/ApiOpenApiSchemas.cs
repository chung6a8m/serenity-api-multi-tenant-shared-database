using SerenityApi.Administration;
using SerenityApi.Lookups;
using System.Text.Json.Nodes;

namespace SerenityApi.Initialization;

internal static partial class ApiOpenApiSchemas
{
    public static JsonObject Create()
    {
        var listInput = Object(
            ("Skip", PageSkip()),
            ("Take", PageTake()),
            ("ExcludeTotalCount", Nullable(Boolean())),
            ("IncludeMore", Nullable(Boolean())),
            ("Sort", WarehouseSort()),
            ("Criteria", Nullable(Criteria())),
            ("EqualityFilter", Describe(new JsonObject
            {
                ["anyOf"] = new JsonArray(Ref("WarehouseEqualityFilter"), new JsonObject { ["type"] = "null" })
            }, "Filter by public field values. A null value is ignored.")),
            ("ExcludeColumns", ExcludedWarehouseColumns()),
            ("IncludeColumns", Nullable(ArrayOf(WarehouseColumn(), maxItems: 4))),
            ("ContainsText", Nullable(Text(maxLength: 256))));
        var retrieveInput = Require(Object(
            ("EntityId", Text("uuid")),
            ("ExcludeColumns", ExcludedWarehouseColumns()),
            ("IncludeColumns", Nullable(ArrayOf(WarehouseColumn(), maxItems: 4)))), "EntityId");
        var updateEntity = Object(
            ("Code", WarehouseText(32)),
            ("Name", WarehouseText(256)),
            ("Note", Describe(Nullable(WarehouseText(1000, nonBlank: false)),
                "Omit to keep the existing note. Send null to clear it.")),
            ("IsActive", Boolean()));
        updateEntity["minProperties"] = 1;

        return new JsonObject
        {
            ["ListInput"] = listInput,
            ["RetrieveInput"] = retrieveInput,
            ["WarehouseEqualityFilter"] = Object(
                ("WarehouseId", Nullable(Text("uuid"))),
                ("Code", Nullable(Text(maxLength: 32))),
                ("Name", Nullable(Text(maxLength: 256))),
                ("Note", Nullable(Text(maxLength: 1000)))),
            ["WarehouseRow"] = Require(Object(
                ("WarehouseId", Text("uuid")),
                ("Code", Text(maxLength: 32)),
                ("Name", Text(maxLength: 256)),
                ("Note", Describe(Text(maxLength: 1000), "Omitted when null or excluded from selection.")),
                ("IsActive", Boolean()),
                ("Version", Describe(NonEmptyUuid(), "Opaque version to supply on Update or Delete."))), "IsActive", "Version"),
            ["WarehouseCreateEntity"] = Require(Object(
                ("Code", WarehouseText(32)),
                ("Name", WarehouseText(256)),
                ("Note", Nullable(WarehouseText(1000, nonBlank: false))),
                ("IsActive", new JsonObject { ["type"] = "boolean", ["default"] = true })), "Code", "Name"),
            ["WarehouseUpdateEntity"] = updateEntity,
            ["WarehouseCreateInput"] = Require(Object(("Entity", Ref("WarehouseCreateEntity"))), "Entity"),
            ["WarehouseUpdateInput"] = Require(Object(
                ("EntityId", NonEmptyUuid()),
                ("Version", NonEmptyUuid()),
                ("Entity", Ref("WarehouseUpdateEntity"))), "EntityId", "Version", "Entity"),
            ["WarehouseDeleteInput"] = Require(Object(("EntityId", NonEmptyUuid()), ("Version", NonEmptyUuid())),
                "EntityId", "Version"),
            ["WarehouseSaveResponse"] = Require(Object(
                ("EntityId", NonEmptyUuid()),
                ("Version", Describe(NonEmptyUuid(), "New opaque version to supply on a later Update or Delete."))),
                "EntityId", "Version"),
            ["WarehousePage"] = Require(Object(
                ("Entities", ArrayOf(Ref("WarehouseRow"), maxItems: 200)),
                ("TotalCount", Int32(minimum: 0)),
                ("Skip", Int32(minimum: 0)),
                ("Take", Int32(minimum: 1, maximum: 200)),
                ("More", Boolean())), "Entities", "TotalCount", "Skip", "Take"),
            ["WarehouseDetail"] = Require(Object(("Entity", Ref("WarehouseRow"))), "Entity"),
            ["WarehouseLookupRequest"] = Object(
                ("Search", Describe(Nullable(Text(maxLength: 100)),
                    "Searches Code or Name after trimming. Omitted, null or whitespace-only values match all visible warehouses.")),
                ("Skip", PageSkip()),
                ("Take", PageTake())),
            ["WarehouseLookupItem"] = Require(Object(
                ("WarehouseId", Text("uuid")),
                ("Name", Text(maxLength: 256))), "WarehouseId", "Name"),
            ["WarehouseLookupResponse"] = Require(Object(
                ("Entities", Describe(ArrayOf(Ref("WarehouseLookupItem"), maxItems: 200), "Ordered by Name, then WarehouseId.")),
                ("Skip", Int32(minimum: 0)),
                ("Take", Int32(minimum: 1, maximum: 200)),
                ("More", Boolean())), "Entities", "Skip", "Take", "More"),
            ["AdminRoleLookupRequest"] = Object(
                ("Search", Describe(Nullable(Text(maxLength: LookupQuery.MaxSearchLength)),
                    $"Searches RoleName after trimming. The server checks {LookupQuery.MaxSearchLength} Unicode scalar values before trimming.")),
                ("Skip", Describe(Nullable(Int32(minimum: 0, maximum: AdminRequestLimits.MaximumPageSkip)),
                    "Omitted or null uses zero.")),
                ("Take", PageTake())),
            ["AdminRoleLookupItem"] = Require(Object(
                ("RoleId", Int32(minimum: 1)),
                ("RoleName", Text(maxLength: 100))), "RoleId", "RoleName"),
            ["AdminRoleLookupResponse"] = Require(Object(
                ("Entities", Describe(ArrayOf(Ref("AdminRoleLookupItem"), maxItems: LookupQuery.MaxTake),
                    "Ordered by RoleName, then RoleId.")),
                ("Skip", Int32(minimum: 0, maximum: AdminRequestLimits.MaximumPageSkip)),
                ("Take", Int32(minimum: 1, maximum: LookupQuery.MaxTake)),
                ("More", Boolean())), "Entities", "Skip", "Take", "More"),
            ["AdminRoleReferenceRequest"] = Object(
                ("KnownRevision", Describe(Nullable(ReferenceRevision()), "Opaque revision. Omitted, null or empty requests the full catalog."))),
            ["AdminRoleReferenceResponse"] = Require(Object(
                ("Revision", Describe(ReferenceRevision(isResponse: true), "Opaque content revision.")),
                ("Unchanged", Boolean()),
                ("Entities", Describe(ArrayOf(Ref("AdminRoleLookupItem"), maxItems: AdminRoleReference.MaximumRows),
                    "Ordered by RoleName, then RoleId. Empty when Unchanged is true."))), "Revision", "Unchanged", "Entities"),
            ["AdminPermissionOverride"] = Require(Object(("PermissionKey", Text(maxLength: 100)), ("Granted", Boolean())),
                "PermissionKey", "Granted"),
            ["AdminUserPermissionUpdateRequest"] = AdminAssociation("UserId", "Permissions",
                Unique(ArrayOf(Ref("AdminPermissionOverride"), maxItems: 1000))),
            ["AdminRolePermissionUpdateRequest"] = AdminAssociation("RoleId", "PermissionKeys",
                Unique(ArrayOf(Text(maxLength: 100), maxItems: 1000))),
            ["AdminUserEffectiveResponse"] = Require(Object(("UserId", Int32(1)), ("Version", Text("uuid")),
                ("IsActive", Boolean()), ("Permissions", ArrayOf(Text()))), "UserId", "Version", "IsActive", "Permissions"),
            ["AdminRoleCreateRequest"] = Require(Object(("RoleName", Text(maxLength: 100))), "RoleName"),
            ["AdminRolePatch"] = Require(Object(("RoleName", Text(maxLength: 100))), "RoleName"),
            ["AdminRoleUpdateRequest"] = Require(Object(("RoleId", Int32(1)), ("Version", Text("uuid")),
                ("Entity", Ref("AdminRolePatch"))), "RoleId", "Version", "Entity"),
            ["AdminRoleDeleteRequest"] = Require(Object(("RoleId", Int32(1)), ("Version", Text("uuid"))), "RoleId", "Version"),
            ["AdminRoleVersionResponse"] = Require(Object(("RoleId", Int32(1)), ("Version", Text("uuid"))), "RoleId", "Version"),
            ["AdminUserRoleUpdateRequest"] = AdminAssociation("UserId", "RoleIds", Unique(ArrayOf(Int32(1), maxItems: 1000))),
            ["AdminUserCreateRequest"] = Require(Object(("Username", Text(maxLength: 100)),
                ("DisplayName", Text(maxLength: 100)), ("Email", Nullable(Text(maxLength: 100))),
                ("InitialPassword", SensitivePassword())), "Username", "DisplayName", "InitialPassword"),
            ["AdminUserSetPasswordRequest"] = Require(Object(("UserId", Int32(1)), ("Version", Text("uuid")),
                ("NewPassword", SensitivePassword())), "UserId", "Version", "NewPassword"),
            ["AdminUserUpdateRequest"] = Require(Object(("UserId", Int32(1)), ("Version", Text("uuid")),
                ("Entity", Ref("AdminUserPatch"))), "UserId", "Version", "Entity"),
            ["AdminUserPatch"] = Object(("Username", Text(maxLength: 100)), ("DisplayName", Text(maxLength: 100)),
                ("Email", Nullable(Text(maxLength: 100))), ("IsActive", Boolean())),
            ["AdminUserDeleteRequest"] = Require(Object(("UserId", Int32(1)), ("Version", Text("uuid"))), "UserId", "Version"),
            ["AdminUserVersionResponse"] = Require(Object(("UserId", Int32(1)), ("Version", Text("uuid"))), "UserId", "Version"),
            ["AdminUserListRequest"] = Object(("Skip", Nullable(Int32(0, int.MaxValue - 201))), ("Take", Nullable(Int32(1, 200))),
                ("Search", Nullable(Text(maxLength: 100))), ("Sort", Nullable(ArrayOf(Text(maxLength: 24), maxItems: 3))),
                ("IsActive", Nullable(Boolean())), ("RoleId", Nullable(Int32(1)))),
            ["AdminPageRequest"] = Object(("Skip", Nullable(Int32(0, int.MaxValue - 201))), ("Take", Nullable(Int32(1, 200))),
                ("Search", Nullable(Text(maxLength: 100))), ("Sort", Nullable(ArrayOf(Text(maxLength: 24), maxItems: 3)))),
            ["AdminPermissionListRequest"] = Object(("Skip", Nullable(Int32(0, int.MaxValue - 201))),
                ("Take", Nullable(Int32(1, 200))), ("Search", Nullable(Text(maxLength: 100)))),
            ["AdminUserIdRequest"] = Require(Object(("UserId", Int32(1))), "UserId"),
            ["AdminRoleIdRequest"] = Require(Object(("RoleId", Int32(1))), "RoleId"),
            ["AdminUser"] = Require(Object(("UserId", Int32(1)), ("Username", Text(maxLength: 100)),
                ("DisplayName", Text(maxLength: 100)), ("Email", Nullable(Text(maxLength: 100))),
                ("IsActive", Boolean()), ("Version", Text("uuid"))),
                "UserId", "Username", "DisplayName", "Email", "IsActive", "Version"),
            ["AdminRole"] = Require(Object(("RoleId", Int32(1)), ("RoleName", Text(maxLength: 100)), ("Version", Text("uuid"))),
                "RoleId", "RoleName", "Version"),
            ["AdminUserRetrieveResponse"] = Require(Object(("Entity", Ref("AdminUser"))), "Entity"),
            ["AdminRoleRetrieveResponse"] = Require(Object(("Entity", Ref("AdminRole"))), "Entity"),
            ["AdminUserPage"] = AdminPage("AdminUser"),
            ["AdminRolePage"] = AdminPage("AdminRole"),
            ["AdminPermissionPage"] = AdminPage("AdminPermissionInfo"),
            ["AdminUserRoleListResponse"] = AdminAssociation("UserId", "RoleIds", ArrayOf(Int32(1), maxItems: 1000)),
            ["AdminUserPermission"] = Require(Object(("PermissionKey", Text(maxLength: 100)), ("Granted", Boolean())),
                "PermissionKey", "Granted"),
            ["AdminUserPermissionListResponse"] = AdminAssociation("UserId", "Permissions",
                ArrayOf(Ref("AdminUserPermission"), maxItems: 1000)),
            ["AdminUserRolePermissionsResponse"] = AdminAssociation("UserId", "PermissionKeys",
                ArrayOf(Text(maxLength: 100), maxItems: 1000)),
            ["AdminRolePermissionListResponse"] = AdminAssociation("RoleId", "PermissionKeys",
                ArrayOf(Text(maxLength: 100), maxItems: 1000)),
            ["AdminPermissionInfo"] = Require(Object(("PermissionKey", Text(maxLength: 100)),
                ("Title", Text()), ("Group", Text()), ("Implies", ArrayOf(Text())),
                ("CanGrant", Boolean())), "PermissionKey", "Title", "Group", "Implies", "CanGrant"),
            ["AdminPermissionTreeRequest"] = Object(),
            ["AdminPermissionTreeNode"] = Require(Object(("Key", Text()), ("Title", Text()),
                ("IsGroup", Boolean()), ("CanGrant", Boolean()), ("Implies", ArrayOf(Text())),
                ("Children", ArrayOf(Ref("AdminPermissionTreeNode")))), "Key", "Title", "IsGroup", "CanGrant", "Implies", "Children"),
            ["AdminPermissionTreeResponse"] = Require(Object(("Roots", ArrayOf(Ref("AdminPermissionTreeNode")))), "Roots"),
            ["MeResponse"] = Require(Object(
                ("Subject", Describe(Text(), "Stable account subject.")),
                ("DisplayName", Text()),
                ("Permissions", ArrayOf(Text())),
                ("Operations", Describe(ArrayOf(Text()), "Current authorized OpenAPI operation IDs, sorted in ordinal order."))),
                "Subject", "DisplayName", "Permissions", "Operations"),
            ["SessionInfo"] = Require(Object(
                ("SessionId", Describe(Text("uuid"), "Opaque session ID visible to its owner.")),
                ("IsCurrent", Boolean()),
                ("CreatedAt", Text("date-time")),
                ("LastSeenAt", Text("date-time")),
                ("AbsoluteExpiresAt", Text("date-time")),
                ("ClientId", Text())), "SessionId", "IsCurrent", "CreatedAt", "LastSeenAt", "AbsoluteExpiresAt", "ClientId"),
            ["SessionList"] = Require(Object(("Entities", ArrayOf(Ref("SessionInfo")))), "Entities"),
            ["RevokeSessionInput"] = Require(Object(("SessionId", new JsonObject
            {
                ["type"] = "string",
                ["format"] = "uuid",
                ["not"] = new JsonObject { ["const"] = "00000000-0000-0000-0000-000000000000" }
            })), "SessionId"),
            ["RevokeAllSessionsInput"] = Object(),
            ["EmptyResponse"] = Object(),
            ["ServiceFailure"] = Require(Object(("Error", Ref("ServiceError"))), "Error"),
            ["ServiceError"] = Require(Object(
                ("Code", Text()),
                ("Message", Text()),
                ("Arguments", Text()),
                ("ErrorId", Text())), "Code", "Message")
        };
    }

    public static JsonObject Ref(string schema) => new() { ["$ref"] = "#/components/schemas/" + schema };

    private static JsonObject Criteria() => Describe(new JsonObject
    {
        ["type"] = "array",
        ["minItems"] = 3,
        ["maxItems"] = 3,
        ["items"] = new JsonObject(),
        ["prefixItems"] = new JsonArray(
            new JsonObject
            {
                ["type"] = "array",
                ["minItems"] = 1,
                ["maxItems"] = 1,
                ["items"] = WarehouseColumn()
            },
            new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("=", "!=", ">", ">=", "<", "<=") },
            Text(maxLength: 1000)),
        ["allOf"] = new JsonArray(
            CriteriaValue("WarehouseId", Text("uuid")),
            CriteriaValue("Code", Text(maxLength: 32)),
            CriteriaValue("Name", Text(maxLength: 256))),
        ["examples"] = new JsonArray(new JsonArray(new JsonArray("Code"), "=", "SAPI-DEMO"))
    }, "Native Serenity comparison criteria for a single public field. WarehouseId requires a UUID value.");

    private static JsonObject CriteriaValue(string column, JsonObject value) => new()
    {
        ["if"] = new JsonObject { ["prefixItems"] = new JsonArray(ArrayOf(new JsonObject { ["const"] = column })) },
        ["then"] = new JsonObject { ["prefixItems"] = new JsonArray(new JsonObject(), new JsonObject(), value) }
    };

    private static string[] WarehouseColumns => ["WarehouseId", "Code", "Name", "Note"];

    private static JsonObject WarehouseColumn() => new()
    {
        ["type"] = "string",
        ["enum"] = new JsonArray(WarehouseColumns.Select(column => (JsonNode?)column).ToArray())
    };

    private static JsonObject WarehouseSort()
    {
        var schema = Nullable(ArrayOf(new JsonObject
        {
            ["type"] = "string",
            ["pattern"] = "^(WarehouseId|Code|Name|Note)( desc)?$",
            ["examples"] = new JsonArray("Name", "Name desc")
        }, maxItems: 4));
        schema["uniqueItems"] = true;
        schema["allOf"] = new JsonArray(WarehouseColumns.Select(column => (JsonNode?)new JsonObject
        {
            ["not"] = new JsonObject
            {
                ["type"] = "array",
                ["allOf"] = new JsonArray(Contains(column), Contains(column + " desc"))
            }
        }).ToArray());
        return Describe(schema, "Each field may appear at most once, regardless of direction.");
    }

    private static JsonObject ExcludedWarehouseColumns()
    {
        var schema = Nullable(ArrayOf(WarehouseColumn(), maxItems: 4));
        schema["not"] = new JsonObject
        {
            ["type"] = "array",
            ["allOf"] = new JsonArray(WarehouseColumns.Select(column => (JsonNode?)Contains(column)).ToArray())
        };
        return Describe(schema, "At least one public column must remain in the projection.");
    }

    private static JsonObject Contains(string value) => new() { ["contains"] = new JsonObject { ["const"] = value } };

    private static JsonObject Unique(JsonObject array)
    {
        array["uniqueItems"] = true;
        return array;
    }

    private static JsonObject SensitivePassword()
    {
        var schema = Text(maxLength: 1024);
        schema["writeOnly"] = true;
        schema["x-sensitive"] = true;
        return schema;
    }

    private static JsonObject AdminPage(string entity) => Require(Object(("Entities", ArrayOf(Ref(entity), maxItems: 200)),
        ("Skip", Int32(0)), ("Take", Int32(1, 200)), ("More", Boolean()), ("TotalCount", Int32(0))),
        "Entities", "Skip", "Take", "More", "TotalCount");

    private static JsonObject AdminAssociation(string id, string collection, JsonObject itemSchema) =>
        Require(Object((id, Int32(1)), ("Version", Text("uuid")), (collection, itemSchema)), id, "Version", collection);

    private static JsonObject Object(params (string Name, JsonObject Schema)[] properties)
    {
        var fields = new JsonObject();
        foreach (var (name, schema) in properties)
            fields.Add(name, schema);
        return new JsonObject { ["type"] = "object", ["properties"] = fields, ["additionalProperties"] = false };
    }

    private static JsonObject Require(JsonObject schema, params string[] required)
    {
        schema["required"] = new JsonArray(required.Select(value => (JsonNode?)value).ToArray());
        return schema;
    }

    private static JsonObject Int32(int minimum, int maximum = int.MaxValue) => new()
    {
        ["type"] = "integer", ["format"] = "int32", ["minimum"] = minimum, ["maximum"] = maximum
    };

    private static JsonObject ReferenceRevision(bool isResponse = false)
    {
        var schema = Text(maxLength: isResponse ? 67 : 128);
        schema["pattern"] = isResponse ? "^v1\\.[0-9a-f]{64}$" : "^[!-~]*(?![\\s\\S])";
        return schema;
    }

    private static JsonObject Text(string? format = null, int? maxLength = null)
    {
        var schema = new JsonObject { ["type"] = "string" };
        if (format is not null)
            schema["format"] = format;
        if (maxLength is not null)
            schema["maxLength"] = maxLength;
        return schema;
    }

    private static JsonObject WarehouseText(int maxLength, bool nonBlank = true)
    {
        var schema = Text(maxLength: maxLength);
        schema["x-max-utf16-length"] = maxLength;
        if (nonBlank)
            schema["pattern"] = @"\S";
        return schema;
    }

    private static JsonObject NonEmptyUuid() => new()
    {
        ["type"] = "string",
        ["format"] = "uuid",
        ["not"] = new JsonObject { ["const"] = "00000000-0000-0000-0000-000000000000" }
    };

    private static JsonObject ArrayOf(JsonObject item, int? maxItems = null)
    {
        var schema = new JsonObject { ["type"] = "array", ["items"] = item };
        if (maxItems is not null)
            schema["maxItems"] = maxItems;
        return schema;
    }

    private static JsonObject PageSkip() => Describe(Nullable(Int32(minimum: 0)), "Omitted or null uses zero.");

    private static JsonObject PageTake() => Describe(Nullable(Int32(minimum: 0)),
        "The server uses 50 when absent, null or zero and caps positive values at 200.");

    private static JsonObject Boolean() => new() { ["type"] = "boolean" };

    private static JsonObject Nullable(JsonObject schema)
    {
        schema["type"] = new JsonArray(schema["type"]!.GetValue<string>(), "null");
        return schema;
    }

    private static JsonObject Describe(JsonObject schema, string description)
    {
        schema["description"] = description;
        return schema;
    }
}
