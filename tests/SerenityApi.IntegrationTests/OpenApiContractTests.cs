using Json.Schema;
using Microsoft.Data.SqlClient;
using SerenityApi.Warehouse;
using SerenityApi.Authentication;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class OpenApiContractTests(AdministrationTwoRootsFixture fixture) : IClassFixture<AdministrationTwoRootsFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task HostOpenApiDescribesOnlyThePublishedOperationsAndMatchesTheirWireResponses()
    {
        using var client = fixture.CreateClient();
        using var response = await client.GetAsync("/openapi/api-v1.json", Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var responseText = await response.Content.ReadAsStringAsync(Cancellation);
        var snapshot = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "api-v1.openapi.json"), Cancellation);
        Assert.Equal(snapshot, responseText);
        var openApi = JsonNode.Parse(responseText)!;
        var paths = openApi["paths"]!.AsObject();
        Assert.Equal(
            [
                "/api/v1/Administration/Permission/List",
                "/api/v1/Administration/Permission/Tree",
                "/api/v1/Administration/Role/Create",
                "/api/v1/Administration/Role/Delete",
                "/api/v1/Administration/Role/List",
                "/api/v1/Administration/Role/Lookup",
                "/api/v1/Administration/Role/Reference",
                "/api/v1/Administration/Role/Retrieve",
                "/api/v1/Administration/Role/Update",
                "/api/v1/Administration/RolePermission/List",
                "/api/v1/Administration/RolePermission/Update",
                "/api/v1/Administration/User/Create",
                "/api/v1/Administration/User/Delete",
                "/api/v1/Administration/User/List",
                "/api/v1/Administration/User/Retrieve",
                "/api/v1/Administration/User/SetPassword",
                "/api/v1/Administration/User/Update",
                "/api/v1/Administration/UserPermission/Effective",
                "/api/v1/Administration/UserPermission/List",
                "/api/v1/Administration/UserPermission/ListRolePermissions",
                "/api/v1/Administration/UserPermission/Update",
                "/api/v1/Administration/UserRole/List",
                "/api/v1/Administration/UserRole/Update",
                "/api/v1/Warehouse/Create", "/api/v1/Warehouse/Delete", "/api/v1/Warehouse/List", "/api/v1/Warehouse/Lookup",
                "/api/v1/Warehouse/Retrieve", "/api/v1/Warehouse/Update", "/api/v1/me",
                "/api/v1/sessions", "/api/v1/sessions/revoke", "/api/v1/sessions/revoke-all"
            ],
            paths.Select(path => path.Key).Order(StringComparer.Ordinal));

        var documentedIds = paths.SelectMany(path => path.Value!.AsObject())
            .Select(method => method.Value!["operationId"]!.GetValue<string>()).Order(StringComparer.Ordinal);
        Assert.Equal(ApiOperationCapabilities.PublishedIds.Order(StringComparer.Ordinal), documentedIds);

        var reader = await AuthenticationProofTests.CreateUser(fixture, "openapi-reader", allowRead: true);
        var token = await AuthenticationProofTests.GrantAccessToken(client, reader);
        const string listInput = """
            {"Take":1,"Sort":["Name desc"],"Criteria":[["Code"],"=","SAPI-DEMO"],
             "EqualityFilter":{"Code":"SAPI-DEMO","Note":null},"ExcludeColumns":["Note"]}
            """;
        var list = await CheckAsync("WarehouseList", "/api/v1/Warehouse/List", HttpMethod.Post, token, listInput);
        Assert.Equal("SAPI-DEMO", Assert.Single(list["Entities"]!.AsArray())!["Code"]!.GetValue<string>());
        var invalidCriteria = await CheckAsync("WarehouseList", "/api/v1/Warehouse/List", HttpMethod.Post, token,
            """{"Criteria":[["NotPublic"],"=","SAPI-DEMO"]}""", HttpStatusCode.BadRequest, requestMatchesSchema: false);
        Assert.NotNull(invalidCriteria["Error"]!["Code"]);
        var listSchema = paths["/api/v1/Warehouse/List"]!["post"]!["requestBody"]!["content"]!["application/json"]!["schema"]!;
        Assert.False(SchemaAllows(listSchema,
            JsonSerializer.SerializeToElement(new { Criteria = new object[] { new[] { "WarehouseId" }, "=", "SAPI-DEMO" } })));

        const string id = "00000000-0000-4000-8000-000000000001";
        var lookup = await CheckAsync("WarehouseLookup", "/api/v1/Warehouse/Lookup", HttpMethod.Post, token,
            """{"Search":"SAPI-DEMO","Take":1}""");
        var option = Assert.Single(lookup["Entities"]!.AsArray())!;
        Assert.Equal(id, option["WarehouseId"]!.GetValue<string>());
        Assert.NotNull(option["Name"]);
        Assert.Equal(1, lookup["Take"]!.GetValue<int>());
        Assert.False(lookup["More"]!.GetValue<bool>());
        var oversized = await CheckAsync("WarehouseLookup", "/api/v1/Warehouse/Lookup", HttpMethod.Post, token,
            "{}" + new string(' ', 16384), HttpStatusCode.RequestEntityTooLarge);
        Assert.Equal("RequestTooLarge", oversized["Error"]!["Code"]!.GetValue<string>());

        var rolePath = AuthenticationProofTests.AdminRoleLookup;
        var roleLookup = paths[rolePath]!["post"]!;
        Assert.Equal("AdminRoleLookup", roleLookup["operationId"]!.GetValue<string>());
        Assert.Equal("administration.read", Assert.Single(roleLookup["x-required-scopes"]!.AsArray())!.GetValue<string>());
        Assert.Equal("Administration:Security", Assert.Single(roleLookup["x-required-permissions"]!.AsArray())!.GetValue<string>());
        var roleInput = roleLookup["requestBody"]!["content"]!["application/json"]!["schema"]!;
        Assert.True(SchemaAllows(roleInput, JsonSerializer.SerializeToElement(new { Skip = int.MaxValue - 201, Take = 501 })));
        Assert.False(SchemaAllows(roleInput, JsonSerializer.SerializeToElement(new { Skip = int.MaxValue - 200 })));
        var unicodeRoleSearch = "x" + string.Concat(Enumerable.Repeat("😀", 99));
        Assert.True(SchemaAllows(roleInput, JsonSerializer.SerializeToElement(new { Search = unicodeRoleSearch })));
        Assert.False(SchemaAllows(roleInput, JsonSerializer.SerializeToElement(new { Search = unicodeRoleSearch + "😀" })));
        var roleId = openApi["components"]!["schemas"]!["AdminRoleLookupItem"]!["properties"]!["RoleId"]!;
        Assert.Equal("int32", roleId["format"]!.GetValue<string>());
        await CheckAsync("AdminRoleLookup", rolePath, HttpMethod.Post, token, "{}", HttpStatusCode.Forbidden);

        const string treePath = "/api/v1/Administration/Permission/Tree";
        var treeRoot = await AuthenticationProofTests.CreateUser(fixture, "RootFirst", allowRead: false, exactUsername: true);
        using var treeBrowser = fixture.CreateClient();
        var treeAuth = AuthenticationProofTests.AuthorizationRequest.Create(scope: "administration.read");
        var treeCode = await AuthenticationProofTests.GrantCode(treeBrowser, treeRoot, treeAuth);
        using var treeExchange = await AuthenticationProofTests.ExchangeCode(treeBrowser, treeCode, treeAuth.Verifier);
        Assert.Equal(HttpStatusCode.OK, treeExchange.StatusCode);
        using var treeTokens = await AuthenticationProofTests.ReadJson(treeExchange);
        var treeBearer = treeTokens.RootElement.GetProperty("access_token").GetString();
        var tree = await CheckAsync("AdminPermissionTree", treePath, HttpMethod.Post, treeBearer, "{}");
        Assert.Contains(tree["Roots"]!.AsArray(), item => item!["Key"]!.GetValue<string>() == "Warehouse:");
        await CheckAsync("AdminPermissionTree", treePath, HttpMethod.Post, treeBearer, """{"Skip":1}""",
            HttpStatusCode.BadRequest, requestMatchesSchema: false);
        await CheckAsync("AdminPermissionTree", treePath, HttpMethod.Post, token, "{}", HttpStatusCode.Forbidden);
        await CheckAsync("AdminPermissionTree", treePath, HttpMethod.Post, null, "{}", HttpStatusCode.Unauthorized);
        Assert.Equal("POST", paths[treePath]!["post"]!["responses"]!["405"]!["headers"]!["Allow"]!["schema"]!["const"]!.GetValue<string>());

        const string referencePath = AuthenticationProofTests.RoleReferencePath;
        var referenceOperation = paths[referencePath]!["post"]!;
        Assert.Equal("administration.read", Assert.Single(referenceOperation["x-required-scopes"]!.AsArray())!.GetValue<string>());
        Assert.Equal("Administration:Security", Assert.Single(referenceOperation["x-required-permissions"]!.AsArray())!.GetValue<string>());
        Assert.Equal(new[] { "200", "400", "401", "403", "405", "409", "413", "415", "500", "503" },
            referenceOperation["responses"]!.AsObject().Select(x => x.Key));
        var reference = await CheckAsync("AdminRoleReference", referencePath, HttpMethod.Post, treeBearer,
            """{"KnownRevision":"future.revision"}""");
        Assert.False(reference["Unchanged"]!.GetValue<bool>());
        var unchanged = await CheckAsync("AdminRoleReference", referencePath, HttpMethod.Post, treeBearer,
            JsonSerializer.Serialize(new { KnownRevision = reference["Revision"]!.GetValue<string>() }));
        Assert.True(unchanged["Unchanged"]!.GetValue<bool>());
        Assert.Empty(unchanged["Entities"]!.AsArray());
        await CheckAsync("AdminRoleReference", referencePath, HttpMethod.Post, treeBearer,
            """{"KnownRevision":"x\n"}""", HttpStatusCode.BadRequest, requestMatchesSchema: false);
        await CheckAsync("AdminRoleReference", referencePath, HttpMethod.Post, token, "{}", HttpStatusCode.Forbidden);

        var retrieve = await CheckAsync("WarehouseRetrieve", "/api/v1/Warehouse/Retrieve", HttpMethod.Post, token,
            $$"""{"EntityId":"{{id}}","ExcludeColumns":["Note"]}""");
        Assert.Equal(id, retrieve["Entity"]!["WarehouseId"]!.GetValue<string>());
        Assert.True(retrieve["Entity"]!["IsActive"]!.GetValue<bool>());
        Assert.True(Guid.TryParseExact(retrieve["Entity"]!["Version"]!.GetValue<string>(), "D", out var version));
        Assert.NotEqual(Guid.Empty, version);

        var me = await CheckAsync("GetMe", "/api/v1/me", HttpMethod.Get, token);
        Assert.Equal(WarehousePermissionKeys.Read, Assert.Single(me["Permissions"]!.AsArray())!.GetValue<string>());

        var writer = await AuthenticationProofTests.CreateUser(fixture, "openapi-writer", allowRead: true);
        await using (var connection = new SqlConnection(fixture.ConnectionString))
        {
            await connection.OpenAsync(Cancellation);
            using var grant = connection.CreateCommand();
            grant.CommandText = """
                INSERT INTO dbo.UserPermissions (UserId, PermissionKey, Granted)
                VALUES (@id, 'Warehouse:Create', 1), (@id, 'Warehouse:Update', 1), (@id, 'Warehouse:Delete', 1);
                """;
            grant.Parameters.AddWithValue("@id", writer.Id);
            Assert.Equal(3, await grant.ExecuteNonQueryAsync(Cancellation));
        }
        using var writerClient = fixture.CreateClient();
        var authorization = AuthenticationProofTests.AuthorizationRequest.Create(scope: "warehouse.read warehouse.write");
        var authorizationCode = await AuthenticationProofTests.GrantCode(writerClient, writer, authorization);
        using var exchange = await AuthenticationProofTests.ExchangeCode(writerClient, authorizationCode, authorization.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var tokenResponse = await AuthenticationProofTests.ReadJson(exchange);
        var writerToken = tokenResponse.RootElement.GetProperty("access_token").GetString()!;
        const string createBody = """{"Entity":{"Code":"OPENAPI-WRITE","Name":"Contract write","Note":"Keep me"}}""";
        Assert.Equal("AccessDenied", (await CheckAsync("WarehouseCreate", "/api/v1/Warehouse/Create", HttpMethod.Post,
            token, createBody, HttpStatusCode.Forbidden))["Error"]!["Code"]!.GetValue<string>());
        var created = await CheckAsync("WarehouseCreate", "/api/v1/Warehouse/Create", HttpMethod.Post, writerToken, createBody);
        var createdId = created["EntityId"]!.GetValue<string>();
        var createdVersion = created["Version"]!.GetValue<string>();
        var duplicate = await CheckAsync("WarehouseCreate", "/api/v1/Warehouse/Create", HttpMethod.Post, writerToken,
            createBody, HttpStatusCode.Conflict);
        Assert.Equal("DuplicateWarehouseCode", duplicate["Error"]!["Code"]!.GetValue<string>());

        var updateBody = $$$"""{"EntityId":"{{{createdId}}}","Version":"{{{createdVersion}}}","Entity":{"Note":null,"IsActive":false}}""";
        var updated = await CheckAsync("WarehouseUpdate", "/api/v1/Warehouse/Update", HttpMethod.Post, writerToken, updateBody);
        var updatedVersion = updated["Version"]!.GetValue<string>();
        Assert.NotEqual(createdVersion, updatedVersion);
        var stale = await CheckAsync("WarehouseUpdate", "/api/v1/Warehouse/Update", HttpMethod.Post, writerToken,
            updateBody, HttpStatusCode.Conflict);
        Assert.Equal("WarehouseVersionConflict", stale["Error"]!["Code"]!.GetValue<string>());
        var afterUpdate = await CheckAsync("WarehouseRetrieve", "/api/v1/Warehouse/Retrieve", HttpMethod.Post, writerToken,
            $$"""{"EntityId":"{{createdId}}"}""");
        Assert.Equal(updatedVersion, afterUpdate["Entity"]!["Version"]!.GetValue<string>());
        Assert.False(afterUpdate["Entity"]!["IsActive"]!.GetValue<bool>());
        Assert.False(afterUpdate["Entity"]!.AsObject().ContainsKey("Note"));
        var deleted = await CheckAsync("WarehouseDelete", "/api/v1/Warehouse/Delete", HttpMethod.Post, writerToken,
            $$"""{"EntityId":"{{createdId}}","Version":"{{updatedVersion}}"}""");
        Assert.Empty(deleted.AsObject());

        foreach (var action in new[] { "Create", "Update", "Delete" })
        {
            var operation = paths[$"/api/v1/Warehouse/{action}"]!["post"]!;
            Assert.False(operation["x-safe-to-replay"]!.GetValue<bool>());
            Assert.Equal(new[] { "warehouse.read", "warehouse.write" },
                operation["x-required-scopes"]!.AsArray().Select(node => node!.GetValue<string>()));
            Assert.Equal(new[] { WarehousePermissionKeys.Read, "Warehouse:" + action },
                operation["x-required-permissions"]!.AsArray().Select(node => node!.GetValue<string>()));
        }

        var sessions = await CheckAsync("ListSessions", "/api/v1/sessions", HttpMethod.Get, token);
        Assert.True(Assert.Single(sessions["Entities"]!.AsArray())!["IsCurrent"]!.GetValue<bool>());

        var notFound = await CheckAsync("RevokeSession", "/api/v1/sessions/revoke", HttpMethod.Post, token,
            """{"SessionId":"00000000-0000-4000-8000-000000000002"}""", HttpStatusCode.NotFound);
        Assert.Equal("EntityNotFound", notFound["Error"]!["Code"]!.GetValue<string>());

        var rejected = await CheckAsync("GetMe", "/api/v1/me", HttpMethod.Get, null, status: HttpStatusCode.Unauthorized);
        Assert.Equal("NotLoggedIn", rejected["Error"]!["Code"]!.GetValue<string>());

        var revoked = await CheckAsync("RevokeAllSessions", "/api/v1/sessions/revoke-all", HttpMethod.Post, token, "{}");
        Assert.Empty(revoked.AsObject());

        async Task<JsonNode> CheckAsync(string operationId, string path, HttpMethod method, string? accessToken,
            string? requestBody = null, HttpStatusCode status = HttpStatusCode.OK, bool requestMatchesSchema = true)
        {
            var operation = Assert.Single(paths[path]!.AsObject());
            Assert.Equal(method.Method.ToLowerInvariant(), operation.Key);
            var metadata = operation.Value!;
            Assert.Equal(operationId, metadata["operationId"]!.GetValue<string>());
            Assert.NotNull(metadata["security"]!.AsArray().Single()!["Bearer"]);
            Assert.Null(metadata["parameters"]);

            using var request = new HttpRequestMessage(method, path);
            if (accessToken is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            if (requestBody is not null)
            {
                using var requestJson = JsonDocument.Parse(requestBody);
                Assert.Equal(requestMatchesSchema,
                    SchemaAllows(metadata["requestBody"]!["content"]!["application/json"]!["schema"]!, requestJson.RootElement));
                request.Content = new StringContent(requestBody, Encoding.UTF8, "application/json");
            }
            else
                Assert.Null(metadata["requestBody"]);

            using var observed = await client.SendAsync(request, Cancellation);
            var responseBody = await observed.Content.ReadAsStringAsync(Cancellation);
            Assert.True(status == observed.StatusCode,
                $"{operationId}: expected {(int)status}, received {(int)observed.StatusCode}. Body: {responseBody}");
            Assert.True(observed.Headers.CacheControl?.NoStore);
            Assert.Equal("application/json", observed.Content.Headers.ContentType?.MediaType);
            var expected = metadata["responses"]![((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture)]!;
            Assert.True(SchemaAllows(expected["headers"]!["Cache-Control"]!["schema"]!,
                JsonSerializer.SerializeToElement(observed.Headers.CacheControl!.ToString())),
                $"Schema rejected {operationId} Cache-Control: {observed.Headers.CacheControl}.");
            if (status == HttpStatusCode.Unauthorized)
            {
                Assert.NotNull(expected["headers"]!["WWW-Authenticate"]);
                Assert.Contains(observed.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Bearer");
            }
            var payload = JsonNode.Parse(responseBody)!;
            Assert.True(SchemaAllows(expected["content"]!["application/json"]!["schema"]!,
                JsonSerializer.SerializeToElement(payload)), $"Schema rejected {operationId} response with status {status}.");
            return payload;
        }

        bool SchemaAllows(JsonNode schema, JsonElement payload)
        {
            var root = schema.DeepClone().AsObject();
            root["$schema"] = "https://json-schema.org/draft/2020-12/schema";
            root["$defs"] = openApi["components"]!["schemas"]!.DeepClone();
            return JsonSchema.FromText(root.ToJsonString().Replace("#/components/schemas/", "#/$defs/",
                    StringComparison.Ordinal))
                .Evaluate(payload, new EvaluationOptions { RequireFormatValidation = true })
                .IsValid;
        }
    }
}
