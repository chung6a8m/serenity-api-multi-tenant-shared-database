using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using OpenIddict.Validation.AspNetCore;
using SerenityApi.Authentication;
using SerenityApi.Administration;
using SerenityApi.Warehouse;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SerenityApi.Initialization;

internal static partial class ApiOpenApiDocument
{
    private sealed record Operation(string Id, string Response, bool SafeToReplay,
        string? Request = null, bool CanReturnNotFound = false, bool Warehouse = false, Type? BodyType = null,
        string? Conflict = null, bool Administration = false, bool AssociationWrite = false,
        bool DocumentMethodNotAllowed = false);

    // The catalog specializes native request and response types at this HTTP boundary.
    private static readonly Dictionary<(Type Controller, string Action), Operation> Operations = new()
    {
        [(typeof(AdministrationPermissionWriteEndpoint), nameof(AdministrationPermissionWriteEndpoint.UpdateUserPermissions))] =
            new("AdminUserPermissionUpdate", "AdminUserVersionResponse", false, "AdminUserPermissionUpdateRequest",
                BodyType: typeof(AdminUserPermissionUpdateRequest), Administration: true, AssociationWrite: true,
                Conflict: "AdministrationVersionConflict or AssociationSetTooLarge.", CanReturnNotFound: true),
        [(typeof(AdministrationPermissionWriteEndpoint), nameof(AdministrationPermissionWriteEndpoint.UpdateRolePermissions))] =
            new("AdminRolePermissionUpdate", "AdminRoleVersionResponse", false, "AdminRolePermissionUpdateRequest",
                BodyType: typeof(AdminRolePermissionUpdateRequest), Administration: true, AssociationWrite: true,
                Conflict: "AdministrationVersionConflict or AssociationSetTooLarge.", CanReturnNotFound: true),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.EffectivePermissions))] =
            new("AdminUserPermissionEffective", "AdminUserEffectiveResponse", true, "AdminUserIdRequest",
                BodyType: typeof(AdminUserIdRequest), Administration: true, CanReturnNotFound: true),
        [(typeof(AdministrationRoleWriteEndpoint), nameof(AdministrationRoleWriteEndpoint.CreateRole))] =
            new("AdminRoleCreate", "AdminRoleVersionResponse", false, "AdminRoleCreateRequest", BodyType: typeof(AdminRoleCreateRequest),
                Administration: true, Conflict: "DuplicateRoleName."),
        [(typeof(AdministrationRoleWriteEndpoint), nameof(AdministrationRoleWriteEndpoint.UpdateRole))] =
            new("AdminRoleUpdate", "AdminRoleVersionResponse", false, "AdminRoleUpdateRequest", BodyType: typeof(AdminRoleUpdateRequest),
                Administration: true, Conflict: "AdministrationVersionConflict or DuplicateRoleName.", CanReturnNotFound: true),
        [(typeof(AdministrationRoleWriteEndpoint), nameof(AdministrationRoleWriteEndpoint.DeleteRole))] =
            new("AdminRoleDelete", "EmptyResponse", false, "AdminRoleDeleteRequest", BodyType: typeof(AdminRoleDeleteRequest),
                Administration: true, Conflict: "AdministrationVersionConflict or RoleInUse.", CanReturnNotFound: true),
        [(typeof(AdministrationRoleWriteEndpoint), nameof(AdministrationRoleWriteEndpoint.UpdateUserRoles))] =
            new("AdminUserRoleUpdate", "AdminUserVersionResponse", false, "AdminUserRoleUpdateRequest",
                BodyType: typeof(AdminUserRoleUpdateRequest), Administration: true, AssociationWrite: true,
                Conflict: "AdministrationVersionConflict or AssociationSetTooLarge.", CanReturnNotFound: true),
        [(typeof(AdministrationUserWriteEndpoint), nameof(AdministrationUserWriteEndpoint.Create))] =
            new("AdminUserCreate", "AdminUserVersionResponse", false, "AdminUserCreateRequest", BodyType: typeof(AdminUserCreateRequest),
                Administration: true, Conflict: "DuplicateUsername."),
        [(typeof(AdministrationUserWriteEndpoint), nameof(AdministrationUserWriteEndpoint.Update))] =
            new("AdminUserUpdate", "AdminUserVersionResponse", false, "AdminUserUpdateRequest", BodyType: typeof(AdminUserUpdateRequest),
                Administration: true, Conflict: "AdministrationVersionConflict, DuplicateUsername or LastActiveSuperAdmin.", CanReturnNotFound: true),
        [(typeof(AdministrationUserWriteEndpoint), nameof(AdministrationUserWriteEndpoint.SetPassword))] =
            new("AdminUserSetPassword", "AdminUserVersionResponse", false, "AdminUserSetPasswordRequest",
                BodyType: typeof(AdminUserSetPasswordRequest), Administration: true, Conflict: "AdministrationVersionConflict.", CanReturnNotFound: true),
        [(typeof(AdministrationUserWriteEndpoint), nameof(AdministrationUserWriteEndpoint.Delete))] =
            new("AdminUserDelete", "EmptyResponse", false, "AdminUserDeleteRequest", BodyType: typeof(AdminUserDeleteRequest),
                Administration: true, Conflict: "AdministrationVersionConflict, UserInUse or LastActiveSuperAdmin.", CanReturnNotFound: true),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.ListUsers))] =
            new("AdminUserList", "AdminUserPage", true, "AdminUserListRequest", BodyType: typeof(AdminUserListRequest), Administration: true),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.RetrieveUser))] =
            new("AdminUserRetrieve", "AdminUserRetrieveResponse", true, "AdminUserIdRequest", BodyType: typeof(AdminUserIdRequest), Administration: true, CanReturnNotFound: true),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.ListRoles))] =
            new("AdminRoleList", "AdminRolePage", true, "AdminPageRequest", BodyType: typeof(AdminPageRequest), Administration: true),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.LookupRoles))] =
            new("AdminRoleLookup", "AdminRoleLookupResponse", true, "AdminRoleLookupRequest",
                BodyType: typeof(AdminRoleLookupRequest), Administration: true),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.ReferenceRoles))] =
            new("AdminRoleReference", "AdminRoleReferenceResponse", true, "AdminRoleReferenceRequest",
                BodyType: typeof(AdminRoleReferenceRequest), Administration: true, DocumentMethodNotAllowed: true,
                Conflict: "ReferenceCatalogTooLarge. Use the paged role lookup."),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.RetrieveRole))] =
            new("AdminRoleRetrieve", "AdminRoleRetrieveResponse", true, "AdminRoleIdRequest", BodyType: typeof(AdminRoleIdRequest), Administration: true, CanReturnNotFound: true),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.ListUserRoles))] =
            new("AdminUserRoleList", "AdminUserRoleListResponse", true, "AdminUserIdRequest", BodyType: typeof(AdminUserIdRequest), Administration: true, CanReturnNotFound: true, Conflict: "AssociationSetTooLarge."),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.ListUserPermissions))] =
            new("AdminUserPermissionList", "AdminUserPermissionListResponse", true, "AdminUserIdRequest", BodyType: typeof(AdminUserIdRequest), Administration: true, CanReturnNotFound: true, Conflict: "AssociationSetTooLarge."),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.ListRoleDerivedPermissions))] =
            new("AdminUserPermissionListRolePermissions", "AdminUserRolePermissionsResponse", true, "AdminUserIdRequest", BodyType: typeof(AdminUserIdRequest), Administration: true, CanReturnNotFound: true, Conflict: "AssociationSetTooLarge."),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.ListRolePermissions))] =
            new("AdminRolePermissionList", "AdminRolePermissionListResponse", true, "AdminRoleIdRequest", BodyType: typeof(AdminRoleIdRequest), Administration: true, CanReturnNotFound: true, Conflict: "AssociationSetTooLarge."),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.ListPermissions))] =
            new("AdminPermissionList", "AdminPermissionPage", true, "AdminPermissionListRequest", BodyType: typeof(AdminPermissionListRequest), Administration: true),
        [(typeof(AdministrationReadEndpoint), nameof(AdministrationReadEndpoint.PermissionTree))] =
            new("AdminPermissionTree", "AdminPermissionTreeResponse", true, "AdminPermissionTreeRequest",
                BodyType: typeof(AdminPermissionTreeRequest), Administration: true, DocumentMethodNotAllowed: true),
        [(typeof(WarehouseEndpoint), nameof(WarehouseEndpoint.List))] =
            new("WarehouseList", "WarehousePage", true, "ListInput", Warehouse: true, BodyType: typeof(WarehouseListRequest)),
        [(typeof(WarehouseEndpoint), nameof(WarehouseEndpoint.Lookup))] =
            new("WarehouseLookup", "WarehouseLookupResponse", true, "WarehouseLookupRequest",
                Warehouse: true, BodyType: typeof(WarehouseLookupRequest)),
        [(typeof(WarehouseEndpoint), nameof(WarehouseEndpoint.Retrieve))] =
            new("WarehouseRetrieve", "WarehouseDetail", true, "RetrieveInput", CanReturnNotFound: true,
                Warehouse: true, BodyType: typeof(WarehouseRetrieveRequest)),
        [(typeof(WarehouseEndpoint), nameof(WarehouseEndpoint.Create))] =
            new("WarehouseCreate", "WarehouseSaveResponse", false, "WarehouseCreateInput", Warehouse: true,
                BodyType: typeof(WarehouseCreateRequest),
                Conflict: "DuplicateWarehouseCode."),
        [(typeof(WarehouseEndpoint), nameof(WarehouseEndpoint.Update))] =
            new("WarehouseUpdate", "WarehouseSaveResponse", false, "WarehouseUpdateInput", CanReturnNotFound: true,
                Warehouse: true, BodyType: typeof(WarehouseUpdateRequest),
                Conflict: "WarehouseVersionConflict or DuplicateWarehouseCode."),
        [(typeof(WarehouseEndpoint), nameof(WarehouseEndpoint.Delete))] =
            new("WarehouseDelete", "EmptyResponse", false, "WarehouseDeleteInput", CanReturnNotFound: true,
                Warehouse: true, BodyType: typeof(WarehouseDeleteRequest),
                Conflict: "WarehouseVersionConflict."),
        [(typeof(MeController), nameof(MeController.Get))] = new("GetMe", "MeResponse", true),
        [(typeof(SessionController), nameof(SessionController.List))] = new("ListSessions", "SessionList", true),
        [(typeof(SessionController), nameof(SessionController.Revoke))] =
            new("RevokeSession", "EmptyResponse", false, "RevokeSessionInput", CanReturnNotFound: true),
        [(typeof(SessionController), nameof(SessionController.RevokeAll))] =
            new("RevokeAllSessions", "EmptyResponse", false, "RevokeAllSessionsInput")
    };

    public static async Task<string> BuildJsonAsync(WebApplication app)
    {
        var apiExplorer = app.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>();
        var policies = app.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        var paths = new JsonObject();
        var routeEndpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("api/v1/", StringComparison.OrdinalIgnoreCase) == true)
            .OrderBy(endpoint => endpoint.RoutePattern.RawText, StringComparer.Ordinal);
        var found = new HashSet<string>(StringComparer.Ordinal);

        foreach (var endpoint in routeEndpoints)
        {
            var controller = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>();
            if (controller is not null && controller.ControllerTypeInfo.Assembly != typeof(Program).Assembly)
                continue;
            var route = endpoint.RoutePattern.RawText!;
            if (controller is null ||
                !Operations.TryGetValue((controller.ControllerTypeInfo.AsType(), controller.MethodInfo.Name), out var operation))
                throw new InvalidOperationException($"The public route '{route}' needs an OpenAPI operation.");

            var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
            if (methods?.Count != 1 || endpoint.RoutePattern.Parameters.Count != 0 || !found.Add(operation.Id))
                throw new InvalidOperationException($"The route '{route}' must have one documented method and operation ID.");

            var bearer = await AuthorizationPolicy.CombineAsync(policies, endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(),
                endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>());
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null || bearer?.AuthenticationSchemes is not
                [OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme])
                throw new InvalidOperationException($"The route '{route}' must use the published bearer scheme.");

            if (operation.Warehouse || operation.Administration)
            {
                var required = ApiOperationCapabilities.ForOperation(operation.Id);
                var policiesForEndpoint = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                    .Select(metadata => metadata.Policy).OfType<string>().ToHashSet(StringComparer.Ordinal);
                var expectedPolicies = required.Scopes.Select(scope => scope switch
                {
                    ProofAuthentication.WarehouseScope => WarehouseEndpoint.ReadPolicy,
                    ProofAuthentication.WarehouseWriteScope => WarehouseEndpoint.WritePolicy,
                    ProofAuthentication.AdministrationReadScope => "AdministrationRead",
                    ProofAuthentication.AdministrationWriteScope => "AdministrationWrite",
                    _ => throw new InvalidOperationException("Unknown scope in capability catalog.")
                });
                var servicePermissions = endpoint.Metadata.GetOrderedMetadata<ServiceAuthorizeAttribute>()
                    .Select(attribute => attribute.Permission).OfType<string>().ToHashSet(StringComparer.Ordinal);
                if (!policiesForEndpoint.SetEquals(expectedPolicies) || !servicePermissions.SetEquals(required.Permissions))
                    throw new InvalidOperationException($"The operation prerequisites for '{route}' differ from its endpoint.");
            }

            if (operation.BodyType is not null)
            {
                var description = apiExplorer.ApiDescriptionGroups.Items.SelectMany(group => group.Items)
                    .Single(api => api.RelativePath == route && api.HttpMethod == methods[0]);
                if (description.ParameterDescriptions is not [{ Source: var source, Type: var type }] ||
                    source != BindingSource.Body || type != operation.BodyType ||
                    description.SupportedRequestFormats.All(format => format.MediaType != "application/json"))
                    throw new InvalidOperationException($"The route '{route}' has changed its JSON body binding.");
            }

            paths.Add("/" + route, new JsonObject { [methods[0].ToLowerInvariant()] = Describe(operation) });
        }

        if (found.Count != Operations.Count || !found.SetEquals(ApiOperationCapabilities.PublishedIds))
            throw new InvalidOperationException("One or more documented public API operations are not mapped.");

        var document = new JsonObject
        {
            ["openapi"] = "3.1.0",
            ["info"] = new JsonObject
            {
                ["title"] = "Serenity API",
                ["version"] = "1.10.0",
                ["description"] = "Development v1 HTTP contract. Warehouse JSON requests have a configurable body size limit (16 KiB by default). " +
                    "A method unsupported by a published route receives 405 with Allow. OAuth/OIDC has its own protocol contract."
            },
            ["paths"] = paths,
            ["components"] = new JsonObject
            {
                ["securitySchemes"] = new JsonObject
                {
                    ["Bearer"] = new JsonObject
                    {
                        ["type"] = "http",
                        ["scheme"] = "bearer",
                        ["description"] = "Opaque access token for the warehouse-api audience."
                    }
                },
                ["schemas"] = ApiOpenApiSchemas.Create()
            }
        };
        return document.ToJsonString(new JsonSerializerOptions(JsonSerializerOptions.Default)
        {
            WriteIndented = true,
            NewLine = "\n"
        }) + "\n";
    }

    private static JsonObject Describe(Operation operation)
    {
        var required = ApiOperationCapabilities.ForOperation(operation.Id);
        var responses = new SortedDictionary<int, string>
        {
            [200] = "Successful response.",
            [401] = "Missing, invalid or stale bearer token.",
            [500] = "Unexpected server error.",
            [503] = "Security authority temporarily unavailable."
        };
        if (operation.Request is not null)
        {
            responses[400] = "Invalid request body or arguments.";
            responses[415] = "Unsupported request media type.";
        }
        if (operation.Warehouse || operation.Administration)
        {
            responses[403] = operation.Administration ? "The bearer lacks an administration scope or permission." :
                required.Permissions.Length == 1
                ? "The bearer lacks Warehouse scope or read permission."
                : "The bearer lacks Warehouse scope, read permission, or permission for this operation.";
            responses[413] = operation.AssociationWrite ? "The request body exceeds 1 MiB." :
                operation.Administration ? "The request body exceeds 64 KiB." :
                "The request body exceeds the configured Warehouse JSON byte limit.";
        }
        if (operation.CanReturnNotFound)
            responses[404] = "No matching resource is visible to the caller.";
        if (operation.DocumentMethodNotAllowed)
            responses[405] = "This route supports POST only.";
        if (operation.Conflict is not null)
            responses[409] = operation.Conflict;

        return DescribeOperation(operation, responses, required.Scopes, required.Permissions);
    }

    private static JsonObject DescribeOperation(Operation operation, SortedDictionary<int, string> responses,
        string[] scopes, string[] permissions)
    {
        var responseObjects = new JsonObject();
        foreach (var (status, description) in responses)
        {
            var headers = new JsonObject
            {
                ["Cache-Control"] = new JsonObject
                {
                    ["required"] = true,
                    ["description"] = "Contains the no-store directive.",
                    ["schema"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["pattern"] = """(^|,)\s*[Nn][Oo]-[Ss][Tt][Oo][Rr][Ee]\s*(,|$)"""
                    }
                }
            };
            if (status == 401)
                headers["WWW-Authenticate"] = new JsonObject
                {
                    ["required"] = true,
                    ["description"] = "Bearer challenge; parameters vary with the rejection reason.",
                    ["schema"] = new JsonObject { ["type"] = "string" }
                };
            if (status == 405)
                headers["Allow"] = new JsonObject
                {
                    ["required"] = true,
                    ["schema"] = new JsonObject { ["type"] = "string", ["const"] = "POST" }
                };
            responseObjects[status.ToString(CultureInfo.InvariantCulture)] = new JsonObject
            {
                ["description"] = description,
                ["headers"] = headers,
                ["content"] = JsonContent(status == 200 ? operation.Response : "ServiceFailure")
            };
        }

        var result = new JsonObject
        {
            ["operationId"] = operation.Id,
            ["security"] = new JsonArray(new JsonObject { ["Bearer"] = new JsonArray() }),
            ["x-safe-to-replay"] = operation.SafeToReplay,
            ["responses"] = responseObjects
        };
        if (operation.Request is not null)
            result["requestBody"] = new JsonObject { ["required"] = true, ["content"] = JsonContent(operation.Request) };
        if (scopes.Length > 0)
            result["x-required-scopes"] = new JsonArray(scopes.Select(scope => (JsonNode?)JsonValue.Create(scope)).ToArray());
        if (permissions.Length > 0)
            result["x-required-permissions"] = new JsonArray(permissions
                .Select(permission => (JsonNode?)JsonValue.Create(permission)).ToArray());
        return result;
    }

    private static JsonObject JsonContent(string schema) => new()
    {
        ["application/json"] = new JsonObject { ["schema"] = ApiOpenApiSchemas.Ref(schema) }
    };
}
