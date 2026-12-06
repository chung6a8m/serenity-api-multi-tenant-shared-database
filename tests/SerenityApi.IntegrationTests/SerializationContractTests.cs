using Json.Schema;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class SerializationContractTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    internal const string Route = "/api/v1/_test/serialization";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SerializerFixturesRoundTripAcrossTheJsonRequestBinder()
    {
        await using var host = CreateFixtureHost();
        using var client = CreateClient(host);
        using var cases = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "serialization-fixture.json"), Cancellation));
        var schema = await ReadSchema();
        var options = new EvaluationOptions { RequireFormatValidation = true };

        foreach (var specimen in cases.RootElement.EnumerateArray())
        {
            var name = specimen.GetProperty("Name").GetString();
            var request = specimen.GetProperty("Request");
            Assert.True(schema.Evaluate(specimen, options).IsValid, $"{name}: schema rejected the specimen.");
            using var response = await Post(client, request.GetRawText());
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{name}: expected 200, got {response.StatusCode}.");
            using var observed = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
            var expectedEntity = specimen.GetProperty("Response").GetProperty("Entity");
            var actualEntity = observed.RootElement.GetProperty("Entity");
            Assert.True(JsonElement.DeepEquals(expectedEntity, actualEntity), $"{name}: response wire value differs.");
            Assert.True(schema.Evaluate(JsonSerializer.SerializeToElement(new
            {
                Name = name,
                Request = request,
                Response = new { Entity = actualEntity }
            }), options).IsValid, $"{name}: schema rejected the HTTP response.");

            // Decimal equality alone does not establish that the numeric token and scale round-trip.
            if (expectedEntity.TryGetProperty("Amount", out var amount))
                Assert.Equal(amount.GetRawText(), actualEntity.GetProperty("Amount").GetRawText());

            var expectedAssignments = request.GetProperty("Entity").EnumerateObject()
                .Select(property => property.Name).Order(StringComparer.Ordinal);
            var actualAssignments = observed.RootElement.GetProperty("Assigned").EnumerateArray()
                .Select(property => property.GetString()).Order(StringComparer.Ordinal);
            Assert.Equal(expectedAssignments, actualAssignments);
        }
    }

    [Theory]
    [InlineData("""{"Sequence":9007199254740993}""")]
    [InlineData("""{"Amount":"0.0000000000000000000000000001"}""")]
    [InlineData("""{"Int32":2147483648}""")]
    [InlineData("""{"BusinessDate":"2024-02-29T00:00:00Z"}""")]
    [InlineData("""{"OffsetAt":"2026-12-03T23:45:00.1234567"}""")]
    [InlineData("""{"Note":null}""")]
    public async Task FixtureSchemaRejectsIncompatibleResponseWireValues(string entity)
    {
        var schema = await ReadSchema();
        using var body = JsonDocument.Parse($$"""
            { "Name": "Invalid", "Request": { "Entity": {} }, "Response": { "Entity": {{entity}} } }
            """);
        Assert.False(schema.Evaluate(body.RootElement, new EvaluationOptions
        {
            RequireFormatValidation = true
        }).IsValid);
    }

    [Fact]
    public async Task DtoAndRowAcceptInputCaseVariantsWhileResponseUsesCanonicalNames()
    {
        await using var host = CreateFixtureHost();
        using var client = CreateClient(host);
        using var response = await Post(client, """{"entity":{"nOtE":"text"},"serverOnly":"attempt"}""");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal("text", body.RootElement.GetProperty("Entity").GetProperty("Note").GetString());
        Assert.Equal("Note", Assert.Single(body.RootElement.GetProperty("Assigned").EnumerateArray()).GetString());
        Assert.False(body.RootElement.GetProperty("ServerOnlyWasSet").GetBoolean());
    }

    [Fact]
    public async Task DateOnlyAndOffsetDatesPreserveTheirValuesAndUtcRowUsesMillisecondPrecision()
    {
        await using var host = CreateFixtureHost();
        using var client = CreateClient(host);
        using var response = await Post(client, """
            {
                "Entity": { "CapturedAt": "2026-12-04T00:30:00.1234567+07:00" },
                "DtoBusinessDate": "2024-02-29",
                "DtoOffsetAt": "2026-12-03T23:45:00.1234567-03:30"
            }
            """);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        var payload = body.RootElement;
        Assert.Equal("2026-12-03T17:30:00.123Z", payload.GetProperty("Entity").GetProperty("CapturedAt").GetString());
        Assert.Equal("2024-02-29", payload.GetProperty("DtoBusinessDate").GetString());
        Assert.Equal("2026-12-03T23:45:00.1234567-03:30", payload.GetProperty("DtoOffsetAt").GetString());
    }

    [Theory]
    [InlineData("""{"Entity":{"UnknownField":1}}""")]
    [InlineData("""{"Entity":{},"UnknownField":1}""")]
    [InlineData("""{"Entity":{"ServerOnly":"attempt"}}""")]
    public async Task UnknownFieldsAndRowPropertiesWithoutPublicFieldsAreRejected(string request)
    {
        await using var host = CreateFixtureHost();
        using var client = CreateClient(host);
        using var response = await Post(client, request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        Assert.Equal("InvalidRequest", body.RootElement.GetProperty("Error").GetProperty("Code").GetString());
    }

    private WebApplicationFactory<Program> CreateFixtureHost() =>
        fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddControllers().AddApplicationPart(typeof(SerializationContractTests).Assembly)));

    private static HttpClient CreateClient(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

    private static async Task<HttpResponseMessage> Post(HttpClient client, string request)
    {
        using var content = new StringContent(request, Encoding.UTF8, "application/json");
        return await client.PostAsync(Route, content, Cancellation);
    }

    private static async Task<JsonSchema> ReadSchema() =>
        JsonSchema.FromText(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "serialization-fixture.schema.json"), Cancellation));
}
