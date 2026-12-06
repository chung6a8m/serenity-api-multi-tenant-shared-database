using Json.Schema;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using SerenityApi.Sdk;
using System.Net;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class TenantAuthorityTests
{
    [Fact]
    public async Task TenantOpenApiMatchesProfileAndAdvertisesOnlyEnabledWrites()
    {
        var (a, _, aOnly, _, _) = await Seed();
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var token = await Issue(browser, aOnly, a);
        using var document = await api.GetAsync("/openapi/api-v2.json", Cancellation);
        Assert.Equal(HttpStatusCode.OK, document.StatusCode);
        using var openApi = await ReadJson(document);
        var paths = openApi.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/v2/Warehouse/List", out _));
        Assert.False(paths.TryGetProperty("/api/v2/Warehouse/Create", out _));
        foreach (var path in paths.EnumerateObject())
            Assert.StartsWith("/api/v2/", path.Name);

        var schemas = openApi.RootElement.GetProperty("components").GetProperty("schemas");
        var schema = JsonSchema.FromText("""
            {"$schema":"https://json-schema.org/draft/2020-12/schema","$ref":"#/$defs/TenantMeResponse","$defs":
            """ + schemas.GetRawText().Replace("#/components/schemas/", "#/$defs/", StringComparison.Ordinal) + "}");
        using var profile = await GetTenantProfile(api, token.Access);
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        using var body = await ReadJson(profile);
        Assert.True(schema.Evaluate(body.RootElement, new EvaluationOptions { RequireFormatValidation = true }).IsValid);
        Assert.Equal(a, body.RootElement.GetProperty("ActiveTenantId").GetGuid());
        RecordReceipt("tenant-contract-profile", "http", new { StatusCode = (int)profile.StatusCode, Body = body.RootElement });

        using var transport = new ApiTransport(fixture.CreateClient(), _ => ValueTask.FromResult(token.Access));
        var sdk = new SerenityApi.Sdk.Tenant.ApiClient(transport);
        var typed = await SerenityApi.Sdk.Tenant.TenantContext.ReadProfileAsync(sdk, a, Cancellation);
        Assert.Equal(a, typed.ActiveTenantId);
        await Assert.ThrowsAsync<ReauthenticationRequiredException>(() =>
            SerenityApi.Sdk.Tenant.TenantContext.ReadProfileAsync(sdk, Guid.NewGuid(), Cancellation));

        await using var cutover = fixture.Host.WithWebHostBuilder(builder =>
            builder.UseSetting("Warehouse:EnableTenantCutover", "true"));
        using var cutoverClient = cutover.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new("https://localhost") });
        using var cutoverDoc = await cutoverClient.GetAsync("/openapi/api-v2.json", Cancellation);
        Assert.Equal(HttpStatusCode.OK, cutoverDoc.StatusCode);
        using var cutoverJson = await ReadJson(cutoverDoc);
        var create = cutoverJson.RootElement.GetProperty("paths").GetProperty("/api/v2/Warehouse/Create").GetProperty("post");
        Assert.True(create.GetProperty("x-requires-warehouse-cutover").GetBoolean());
        Assert.False(create.GetProperty("x-safe-to-replay").GetBoolean());
    }
}
