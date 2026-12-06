using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text.Json;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public class EndpointInventoryTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    internal static string[] DevelopmentProofRoutes =>
        [
            "GET /Account/ChangePassword",
            "POST /Account/ChangePassword",
            "GET /Account/Login",
            "POST /Account/Login",
            "GET /Account/Logout",
            "POST /Account/Logout",
            "POST /api/v1/Administration/Permission/List",
            "POST /api/v1/Administration/Permission/Tree",
            "POST /api/v1/Administration/Role/Create",
            "POST /api/v1/Administration/Role/Delete",
            "POST /api/v1/Administration/Role/List",
            "POST /api/v1/Administration/Role/Lookup",
            "POST /api/v1/Administration/Role/Reference",
            "POST /api/v1/Administration/Role/Retrieve",
            "POST /api/v1/Administration/Role/Update",
            "POST /api/v1/Administration/RolePermission/List",
            "POST /api/v1/Administration/RolePermission/Update",
            "POST /api/v1/Administration/User/Create",
            "POST /api/v1/Administration/User/Delete",
            "POST /api/v1/Administration/User/List",
            "POST /api/v1/Administration/User/Retrieve",
            "POST /api/v1/Administration/User/SetPassword",
            "POST /api/v1/Administration/User/Update",
            "POST /api/v1/Administration/UserPermission/Effective",
            "POST /api/v1/Administration/UserPermission/List",
            "POST /api/v1/Administration/UserPermission/ListRolePermissions",
            "POST /api/v1/Administration/UserPermission/Update",
            "POST /api/v1/Administration/UserRole/List",
            "POST /api/v1/Administration/UserRole/Update",
            "GET /api/v1/me",
            "GET /api/v1/sessions",
            "POST /api/v1/sessions/revoke",
            "POST /api/v1/sessions/revoke-all",
            "POST /api/v1/Warehouse/Create",
            "POST /api/v1/Warehouse/Delete",
            "POST /api/v1/Warehouse/List",
            "POST /api/v1/Warehouse/Lookup",
            "POST /api/v1/Warehouse/Retrieve",
            "POST /api/v1/Warehouse/Update",
            "GET /connect/authorize",
            "POST /connect/authorize",
            "POST /connect/token",
            "GET /health/live",
            "GET /health/ready",
            "GET /openapi/api-v1.json",
            "GET /openapi/warehouse-proof.json"
        ];

    [Fact]
    public void DevelopmentProofExposesOnlyInventoriedRoutesAndMethods()
    {
        var observed = Routes(fixture.Host.Services);
        Assert.Equal(DevelopmentProofRoutes, observed);
        TenantAuthorityTests.RecordReceipt("legacy-development-routes", "route-inventory", observed);
    }

    [Theory]
    [InlineData("/api/v1/Warehouse/Dispose")]
    [InlineData("/api/v1/Warehouse/DisposeAsync")]
    [InlineData("/api/v1/Warehouse/Export")]
    [InlineData("/api/v1/Warehouse/ListExcel")]
    [InlineData("/api/v1/Warehouse/Upload")]
    [InlineData("/api/v1/Warehouse/Download")]
    [InlineData("/DynJS.axd/Lookup.Warehouse-Warehouse.js")]
    [InlineData("/DynamicData/Lookup.Warehouse-Warehouse")]
    [InlineData("/DynJS.axd/Lookup.Administration.Role.js")]
    [InlineData("/DynamicData/Lookup.Administration.Role")]
    [InlineData("/DynamicData/Lookup.Administration.User")]
    [InlineData("/api/v1/Lookups/Administration.Role")]
    [InlineData("/api/v1/Administration/User/Lookup")]
    [InlineData("/api/v1/Warehouse/Reference")]
    [InlineData("/api/v1/Administration/User/Reference")]
    [InlineData("/api/v1/Administration/Permission/Reference")]
    [InlineData("/DynamicData/UserData")]
    [InlineData("/File/Upload")]
    [InlineData("/File/TemporaryUpload")]
    [InlineData("/upload/temporary/example.txt")]
    [InlineData("/upload/Warehouse/1/example.txt")]
    [InlineData("/Administration/User")]
    [InlineData("/Services/Administration/User/List")]
    [InlineData("/Services/BasicSamples/Orders/List")]
    [InlineData("/Northwind/Order")]
    [InlineData("/BasicSamples")]
    public async Task ClosedSurfacesHaveNoGetOrPostRoute(string route)
    {
        using var client = fixture.CreateClient();
        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
        {
            using var request = new HttpRequestMessage(method, route);
            using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task OpenIddictMetadataAndAdvertisedJwksAreServedByMiddleware()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = fixture.CreateClient();
        using var discoveryResponse = await client.GetAsync("/.well-known/openid-configuration", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, discoveryResponse.StatusCode);
        using var discovery = JsonDocument.Parse(await discoveryResponse.Content.ReadAsStringAsync(cancellationToken));
        var metadata = discovery.RootElement;
        Assert.Equal("https://localhost/connect/authorize", metadata.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("https://localhost/connect/token", metadata.GetProperty("token_endpoint").GetString());
        Assert.Equal("https://localhost/.well-known/jwks", metadata.GetProperty("jwks_uri").GetString());
        var endpoints = metadata.EnumerateObject().Where(property => property.Name.EndsWith("_endpoint", StringComparison.Ordinal));
        Assert.Equal(new[] { "authorization_endpoint", "token_endpoint" }, endpoints.Select(property => property.Name).Order());

        using var jwksResponse = await client.GetAsync("/.well-known/jwks", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, jwksResponse.StatusCode);
        using var jwks = JsonDocument.Parse(await jwksResponse.Content.ReadAsStringAsync(cancellationToken));
        Assert.NotEmpty(jwks.RootElement.GetProperty("keys").EnumerateArray());
    }

    [Theory]
    [InlineData("Development", false)]
    [InlineData("Production", true)]
    public async Task ProofRoutesAreAbsentWhenEitherProofGateIsClosed(string environment, bool enableProof)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder
            .UseEnvironment(environment)
            .UseSetting("Authentication:EnableProofClient", enableProof ? "true" : "false"));
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        var observed = Routes(host.Services);
        Assert.Equal(new[] { "GET /health/live" }, observed);
        TenantAuthorityTests.RecordReceipt("default-routes", "route-inventory", new { environment, enableProof, Routes = observed });
        foreach (var route in new[]
        {
            "/Account/Login", "/connect/authorize", "/.well-known/openid-configuration", "/.well-known/jwks",
            "/openapi/api-v1.json", "/openapi/warehouse-proof.json", "/api/v1/me", "/api/v1/Warehouse/Lookup",
            "/openapi/api-v2.json", "/api/v2/me", "/api/v2/tenant-context", "/api/v2/Warehouse/Lookup", "/api/v2/Administration/Role/Reference",
            "/Services/Administration/User/List", "/DynamicData/UserData", "/DynJS.axd/Lookup.Warehouse-Warehouse.js",
            "/File/Upload", "/Administration/User", "/api/v2/Warehouse/Export"
        })
        {
            using var response = await client.GetAsync(route, cancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            using var post = await client.PostAsync(route, null, cancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        }
        using var roleLookup = await client.PostAsync(AuthenticationProofTests.AdminRoleLookup, null, cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, roleLookup.StatusCode);
        using var reference = await client.PostAsync(AuthenticationProofTests.RoleReferencePath, null, cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, reference.StatusCode);
    }

    internal static string[] Routes(IServiceProvider services) =>
        services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(endpoint =>
            {
                var path = $"/{endpoint.RoutePattern.RawText!.TrimStart('/')}";
                var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
                if (methods is not { Count: > 0 })
                    return new[] { (Path: path, Method: "*") };
                return methods.Select(method => (Path: path, Method: method));
            })
            .OrderBy(route => route.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(route => route.Method, StringComparer.Ordinal)
            .Select(route => $"{route.Method} {route.Path}")
            .ToArray();
}
