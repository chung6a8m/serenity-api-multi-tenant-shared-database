using Microsoft.AspNetCore.Authorization;
using SerenityApi.Authentication;
using SerenityApi.Warehouse;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SerenityApi.Initialization;

internal static partial class ApiOpenApiDocument
{
    private sealed record TenantOperation(string Method, Operation Contract, string[] Permissions, bool Cutover = false);

    private static readonly Dictionary<string, TenantOperation> TenantOperations = new(StringComparer.Ordinal)
    {
        [TenantMe.Path] = new("GET", new("GetMe", "TenantMeResponse", true), []),
        [TenantProof.Endpoint] = new("GET", new("GetTenantContext", "TenantContextResponse", true), []),
        ["/api/v2/Warehouse/List"] = WarehouseRead("WarehouseList", "WarehousePage", "ListInput"),
        ["/api/v2/Warehouse/Retrieve"] = WarehouseRead("WarehouseRetrieve", "WarehouseDetail", "RetrieveInput", notFound: true),
        ["/api/v2/Warehouse/Lookup"] = WarehouseRead("WarehouseLookup", "WarehouseLookupResponse", "WarehouseLookupRequest"),
        ["/api/v2/Warehouse/Create"] = WarehouseMutation("WarehouseCreate", "WarehouseSaveResponse", "WarehouseCreateInput", WarehousePermissionKeys.Create),
        ["/api/v2/Warehouse/Update"] = WarehouseMutation("WarehouseUpdate", "WarehouseSaveResponse", "WarehouseUpdateInput", WarehousePermissionKeys.Update, notFound: true),
        ["/api/v2/Warehouse/Delete"] = WarehouseMutation("WarehouseDelete", "EmptyResponse", "WarehouseDeleteInput", WarehousePermissionKeys.Delete, notFound: true),
        ["/api/v2/Administration/Role/List"] = TenantAdmin("AdminRoleList", "TenantRolePage", "TenantAdminPage", read: true),
        ["/api/v2/Administration/Role/Lookup"] = TenantAdmin("AdminRoleLookup", "TenantRoleLookupResponse", "TenantRoleLookupRequest", read: true),
        ["/api/v2/Administration/Role/Reference"] = TenantAdmin("AdminRoleReference", "TenantRoleReferenceResponse", "TenantRoleReferenceRequest", read: true, conflict: "Use paged lookup for a larger catalog."),
        ["/api/v2/Administration/Role/Create"] = TenantAdmin("AdminRoleCreate", "TenantRoleItem", "TenantRoleCreate", conflict: "A role with this name exists."),
        ["/api/v2/Administration/Role/SetPermissions"] = TenantAdmin("AdminRoleSetPermissions", "EmptyResponse", "TenantRolePermissionsSet", notFound: true),
        ["/api/v2/Administration/Membership/List"] = TenantAdmin("AdminMembershipList", "TenantMemberPage", "TenantAdminPage", read: true),
        ["/api/v2/Administration/Membership/SetRoles"] = TenantAdmin("AdminMembershipSetRoles", "EmptyResponse", "TenantMemberRolesSet", notFound: true),
        ["/api/v2/Administration/Membership/SetPermissions"] = TenantAdmin("AdminMembershipSetPermissions", "EmptyResponse", "TenantMemberPermissionsSet", notFound: true),
        ["/api/v2/Administration/Membership/SetActive"] = TenantAdmin("AdminMembershipSetActive", "EmptyResponse", "TenantMemberActiveSet", notFound: true)
    };

    internal static string BuildTenantJson(WebApplication app, bool warehouseCutover)
    {
        var contracts = TenantOperations.Where(pair => warehouseCutover || !pair.Value.Cutover).ToDictionary();
        var paths = new JsonObject();
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var route in ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .OrderBy(endpoint => endpoint.RoutePattern.RawText, StringComparer.Ordinal))
        {
            var path = "/" + route.RoutePattern.RawText?.TrimStart('/');
            if (!path.StartsWith("/api/v2/", StringComparison.OrdinalIgnoreCase))
                continue;

            if (!contracts.TryGetValue(path, out var operation) || !found.Add(path) ||
                route.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is not [var method] || method != operation.Method ||
                route.Metadata.GetMetadata<TenantProof.TenantProofEndpoint>() is null ||
                route.Metadata.GetMetadata<IAuthorizeData>()?.Policy != TenantProof.Policy ||
                route.Metadata.GetMetadata<IAllowAnonymous>() is not null)
                throw new InvalidOperationException($"Tenant route '{path}' differs from its OpenAPI contract.");

            var permissions = route.Metadata.GetOrderedMetadata<ServiceAuthorizeAttribute>()
                .Select(metadata => metadata.Permission).OfType<string>().ToHashSet(StringComparer.Ordinal);
            if (!permissions.SetEquals(operation.Permissions))
                throw new InvalidOperationException($"Tenant permissions for '{path}' differ from its OpenAPI contract.");

            paths.Add(path, new JsonObject { [method.ToLowerInvariant()] = DescribeTenant(operation) });
        }
        if (!found.SetEquals(contracts.Keys))
            throw new InvalidOperationException("One or more tenant OpenAPI operations are not mapped.");

        var schemas = contracts.Values.SelectMany(operation => new[] { operation.Contract.Request, operation.Contract.Response }).OfType<string>();
        var document = new JsonObject
        {
            ["openapi"] = "3.1.0",
            ["info"] = new JsonObject
            {
                ["title"] = "Serenity tenant API",
                ["version"] = "2.0.0",
                ["description"] = "Development tenant proof. Use Authorization Code with S256 PKCE and tenant_id on the authorization request. Tenant changes require a new authorization."
            },
            ["paths"] = paths,
            ["components"] = new JsonObject
            {
                ["securitySchemes"] = new JsonObject
                {
                    ["Bearer"] = new JsonObject { ["type"] = "http", ["scheme"] = "bearer", ["description"] = "Tenant-bound access token." }
                },
                ["schemas"] = ApiOpenApiSchemas.CreateTenant(schemas)
            }
        };
        return document.ToJsonString(new JsonSerializerOptions(JsonSerializerOptions.Default) { WriteIndented = true, NewLine = "\n" }) + "\n";
    }

    private static JsonObject DescribeTenant(TenantOperation operation)
    {
        var contract = operation.Contract;
        var responses = new SortedDictionary<int, string>
        {
            [200] = "Successful response.", [401] = "Missing, invalid or stale tenant bearer token.",
            [500] = "Unexpected server error.", [503] = "Security authority or required schema unavailable."
        };
        if (contract.Request is not null)
        {
            responses[400] = "Invalid request body or arguments.";
            responses[413] = "The request body exceeds the configured limit.";
            responses[415] = "Unsupported request media type.";
        }
        if (operation.Permissions.Length > 0)
            responses[403] = "The caller lacks a permission in the active tenant.";
        if (contract.CanReturnNotFound)
            responses[404] = "No matching resource is visible in the active tenant.";
        if (contract.Conflict is not null)
            responses[409] = contract.Conflict;

        var result = DescribeOperation(contract, responses, [TenantProof.Scope], operation.Permissions);
        result["parameters"] = new JsonArray(new JsonObject
        {
            ["in"] = "header", ["name"] = TenantProof.TenantHeader, ["required"] = false,
            ["description"] = "Assert the tenant already bound to the bearer token.",
            ["schema"] = new JsonObject { ["type"] = "string", ["format"] = "uuid" }
        });
        if (operation.Cutover)
            result["x-requires-warehouse-cutover"] = true;
        return result;
    }

    private static TenantOperation WarehouseRead(string id, string response, string request, bool notFound = false) =>
        new("POST", new(id, response, true, request, notFound), [WarehousePermissionKeys.Read]);

    private static TenantOperation WarehouseMutation(string id, string response, string request, string permission, bool notFound = false) =>
        new("POST", new(id, response, false, request, notFound, Conflict: "Duplicate code or stale Warehouse version."),
            [WarehousePermissionKeys.Read, permission], Cutover: true);

    private static TenantOperation TenantAdmin(string id, string response, string request, bool read = false,
        bool notFound = false, string? conflict = null) =>
        new("POST", new(id, response, read, request, notFound, Conflict: conflict), [TenantPermissions.Admin]);
}
