using Microsoft.AspNetCore.Mvc;
using Json.Schema;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Serenity.Data;
using Serenity.Services;
using SerenityApi.Warehouse;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class ContractProofTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    private const string WarehouseId = "00000000-0000-4000-8000-000000000001";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("List", typeof(WarehouseListRequest))]
    [InlineData("Retrieve", typeof(WarehouseRetrieveRequest))]
    public void ApiExplorerExposesOnlyTheJsonRequest(string action, Type requestType)
    {
        var explorer = fixture.Host.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>();
        var operation = Assert.Single(explorer.ApiDescriptionGroups.Items.SelectMany(group => group.Items),
            description => description.RelativePath == $"api/v1/Warehouse/{action}");
        Assert.Equal("POST", operation.HttpMethod);
        var parameter = Assert.Single(operation.ParameterDescriptions);
        Assert.Equal(BindingSource.Body, parameter.Source);
        Assert.Equal(requestType, parameter.Type);
        Assert.Contains(operation.SupportedRequestFormats, content => content.MediaType == "application/json");
    }

    [Fact]
    public async Task OpenApiMatchesWarehouseResponseAndRequestSnapshots()
    {
        var reader = await AuthenticationProofTests.CreateUser(fixture, "contract-reader", allowRead: true);
        var denied = await AuthenticationProofTests.CreateUser(fixture, "contract-denied", allowRead: false);
        using var readerClient = fixture.CreateClient();
        using var deniedClient = fixture.CreateClient();
        var readerToken = await AuthenticationProofTests.GrantAccessToken(readerClient, reader);
        var deniedToken = await AuthenticationProofTests.GrantAccessToken(deniedClient, denied);

        var retrieve = $$"""{"EntityId":"{{WarehouseId}}"}""";
        var snapshots = new JsonObject
        {
            ["List"] = await Post(readerClient, "List", """{"Skip":0,"Take":1,"ExcludeTotalCount":false}""",
                readerToken, HttpStatusCode.OK),
            ["Retrieve"] = await Post(readerClient, "Retrieve", retrieve, readerToken, HttpStatusCode.OK),
            ["ListUnknownInput"] = await Post(readerClient, "List", """{"UnknownField":1}""", readerToken, HttpStatusCode.BadRequest),
            ["RetrieveUnknownInput"] = await Post(readerClient, "Retrieve",
                $$"""{"EntityId":"{{WarehouseId}}","UnknownField":1}""", readerToken, HttpStatusCode.BadRequest),
            ["RetrieveWithoutBearer"] = await Post(readerClient, "Retrieve", retrieve, null, HttpStatusCode.Unauthorized),
            ["RetrieveDenied"] = await Post(deniedClient, "Retrieve", retrieve, deniedToken, HttpStatusCode.Forbidden),
            ["RetrieveMissing"] = await Post(readerClient, "Retrieve",
                """{"EntityId":"00000000-0000-4000-8000-000000000002"}""", readerToken, HttpStatusCode.NotFound)
        };

        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var setNote = connection.CreateCommand();
        setNote.CommandText = "UPDATE dbo.Warehouses SET Note = N'Synthetic note' WHERE WarehouseId = @id";
        setNote.Parameters.AddWithValue("@id", Guid.Parse(WarehouseId));
        Assert.Equal(1, await setNote.ExecuteNonQueryAsync(Cancellation));
        snapshots["RetrieveWithNote"] = await Post(readerClient, "Retrieve", retrieve, readerToken, HttpStatusCode.OK);
        snapshots["RetrieveWithoutNote"] = await Post(readerClient, "Retrieve",
            $$"""{"EntityId":"{{WarehouseId}}","ExcludeColumns":["Note"]}""", readerToken, HttpStatusCode.OK);

        Assert.Equal(WarehouseId, snapshots["List"]!["Body"]!["Entities"]![0]!["WarehouseId"]!.GetValue<string>());
        Assert.Equal(0, snapshots["List"]!["Body"]!["Skip"]!.GetValue<int>());
        Assert.Equal(1, snapshots["List"]!["Body"]!["Take"]!.GetValue<int>());
        Assert.Equal(1, snapshots["List"]!["Body"]!["TotalCount"]!.GetValue<int>());
        var entity = snapshots["Retrieve"]!["Body"]!["Entity"]!.AsObject();
        Assert.Equal(WarehouseId, entity["WarehouseId"]!.GetValue<string>());
        Assert.Equal("SAPI-DEMO", entity["Code"]!.GetValue<string>());
        Assert.Equal("Synthetic Warehouse", entity["Name"]!.GetValue<string>());
        Assert.False(entity.ContainsKey("Note"));
        Assert.Equal("Synthetic note", snapshots["RetrieveWithNote"]!["Body"]!["Entity"]!["Note"]!.GetValue<string>());
        Assert.False(snapshots["RetrieveWithoutNote"]!["Body"]!["Entity"]!.AsObject().ContainsKey("Note"));
        Assert.Equal("AccessDenied", ErrorCode("RetrieveDenied"));
        Assert.Equal("NotLoggedIn", ErrorCode("RetrieveWithoutBearer"));
        Assert.Equal("EntityNotFound", ErrorCode("RetrieveMissing"));
        Assert.Equal("InvalidRequest", ErrorCode("ListUnknownInput"));
        Assert.Equal("InvalidRequest", ErrorCode("RetrieveUnknownInput"));
        foreach (var specimen in snapshots.Select(pair => pair.Value!["Body"]!["Error"]).OfType<JsonObject>())
            Assert.False(specimen.ContainsKey("Details"));

        // The SAPI-00C artifact is historical. Compare its original wire fields and keep the
        // full current responses under the versioned schema in OpenApiContractTests.
        foreach (var (name, specimen) in snapshots)
        {
            var body = specimen!["Body"]!;
            if (name == "List")
            {
                foreach (var row in body["Entities"]!.AsArray())
                    RemoveAdditiveFields(row!.AsObject());
            }
            if (body["Entity"] is JsonObject rowEntity)
                RemoveAdditiveFields(rowEntity);
        }
        await VerifyOpenApi(readerClient, snapshots);

        var output = Environment.GetEnvironmentVariable("SAPI_CONTRACT_CAPTURE");
        if (!string.IsNullOrEmpty(output))
            await File.WriteAllTextAsync(output,
                snapshots.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n", Cancellation);
        else
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(await File.ReadAllTextAsync(
                Path.Combine(AppContext.BaseDirectory, "warehouse-http.json"), Cancellation)), snapshots),
                "Warehouse HTTP specimens changed. Review the observed wire contract before updating the snapshot.");

        string ErrorCode(string specimen) => snapshots[specimen]!["Body"]!["Error"]!["Code"]!.GetValue<string>();

        static void RemoveAdditiveFields(JsonObject row)
        {
            row.Remove("IsActive");
            row.Remove("Version");
        }
    }

    private static async Task VerifyOpenApi(HttpClient client, JsonObject snapshots)
    {
        using var response = await client.GetAsync("/openapi/warehouse-proof.json", Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var openApi = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))!;
        var paths = openApi["paths"]!.AsObject();
        Assert.Equal(new[] { "/api/v1/Warehouse/List", "/api/v1/Warehouse/Retrieve" },
            paths.Select(path => path.Key).Order(StringComparer.Ordinal));
        Assert.Empty(Assert.Single(openApi["security"]!.AsArray())!["WarehouseBearer"]!.AsArray());
        var security = openApi["components"]!["securitySchemes"]!["WarehouseBearer"]!;
        Assert.Equal("http", security["type"]!.GetValue<string>());
        Assert.Equal("bearer", security["scheme"]!.GetValue<string>());

        foreach (var (name, specimen) in snapshots)
        {
            var path = specimen!["Path"]!.GetValue<string>();
            var operation = paths[path]!["post"]!;
            Assert.Null(operation["parameters"]);
            var status = specimen["Status"]!.GetValue<int>();
            var media = specimen["ContentType"]!.GetValue<string>();
            var requestSchema = operation["requestBody"]!["content"]!["application/json"]!["schema"]!;
            var responseSchema = operation["responses"]![status.ToString(System.Globalization.CultureInfo.InvariantCulture)]!
                ["content"]![media]!["schema"]!;
            Assert.True(SchemaAllows(responseSchema, specimen["Body"]!), $"Schema rejected the response in {name}.");
            Assert.Equal(status != 400, SchemaAllows(requestSchema, specimen["Request"]!));
        }

        bool SchemaAllows(JsonNode schema, JsonNode payload)
        {
            var root = schema.DeepClone().AsObject();
            root["$schema"] = "https://json-schema.org/draft/2020-12/schema";
            root["$defs"] = openApi["components"]!["schemas"]!.DeepClone();
            return JsonSchema.FromText(root.ToJsonString().Replace("#/components/schemas/", "#/$defs/",
                    StringComparison.Ordinal))
                .Evaluate(JsonSerializer.SerializeToElement(payload), new EvaluationOptions { RequireFormatValidation = true })
                .IsValid;
        }
    }

    [Fact]
    public void OmittedAndNullRemainDistinct()
    {
        var options = fixture.Host.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;
        var omitted = JsonSerializer.Deserialize<WarehouseRow>("{}", options)!;
        var explicitNull = JsonSerializer.Deserialize<WarehouseRow>("""{"Note":null}""", options)!;

        Assert.False(omitted.IsAssigned(omitted.GetFields().Note));
        Assert.True(explicitNull.IsAssigned(explicitNull.GetFields().Note));
        Assert.Null(explicitNull.Note);
    }

    [Fact]
    public void PrecisionAndUtcTimestampFollowTheRegisteredRowConverter()
    {
        var options = fixture.Host.Services.GetRequiredService<IOptions<JsonOptions>>().Value.JsonSerializerOptions;
        var row = new WireTypesRow
        {
            Sequence = 9007199254740993L,
            CapturedAt = new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Utc)
        };
        var json = JsonSerializer.Serialize(row, options);
        using var document = JsonDocument.Parse(json);

        Assert.Equal("9007199254740993", document.RootElement.GetProperty("Sequence").GetString());
        Assert.Equal("2026-12-04T10:00:00.000Z", document.RootElement.GetProperty("CapturedAt").GetString());
        var restored = JsonSerializer.Deserialize<WireTypesRow>(json, options)!;
        Assert.Equal(row.Sequence, restored.Sequence);
        Assert.Equal(row.CapturedAt, restored.CapturedAt);
        Assert.Equal(DateTimeKind.Utc, restored.CapturedAt!.Value.Kind);
    }

    private static async Task<JsonObject> Post(HttpClient client, string action, string body, string? token,
        HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/Warehouse/{action}")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request, Cancellation);
        Assert.Equal(expected, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.True(response.Headers.CacheControl?.NoStore);
        if (expected == HttpStatusCode.Unauthorized)
            Assert.Contains(response.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Bearer");
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        Assert.Equal("application/json", mediaType);
        return new JsonObject
        {
            ["Path"] = request.RequestUri!.AbsolutePath,
            ["Request"] = JsonNode.Parse(body),
            ["Status"] = (int)response.StatusCode,
            ["ContentType"] = mediaType,
            ["Body"] = JsonNode.Parse(await response.Content.ReadAsStringAsync(Cancellation))
        };
    }

    public sealed class WireTypesRow : Row<WireTypesRow.RowFields>
    {
        public long? Sequence { get => fields.Sequence[this]; set => fields.Sequence[this] = value; }
        [DateTimeKind(DateTimeKind.Utc)]
        public DateTime? CapturedAt { get => fields.CapturedAt[this]; set => fields.CapturedAt[this] = value; }

        public sealed class RowFields : RowFieldsBase
        {
            public Int64Field Sequence = null!;
            public DateTimeField CapturedAt = null!;
        }
    }
}
