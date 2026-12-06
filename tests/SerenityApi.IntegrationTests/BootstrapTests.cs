using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Serenity.Abstractions;
using Serenity;
using Serenity.Data;
using SerenityApi.Initialization;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public class BootstrapTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task CleanHostStartsWithSyntheticDatabase()
    {
        var services = fixture.Host.Services;
        using var client = fixture.CreateClient();
        using var response = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var status = Assert.Single(body.RootElement.EnumerateObject());
        Assert.Equal("Status", status.Name);
        Assert.Equal("ok", status.Value.GetString());

        using var connection = services.GetRequiredService<ISqlConnections>().NewByKey("Default");
        Assert.Equal(fixture.DatabaseName, SqlMapper.Query<string>(connection, "SELECT DB_NAME()").Single());
        var user = Assert.IsType<UserDefinition>(services.GetRequiredService<IUserRetrieveService>().ById("1"));
        Assert.Equal("sapi-bootstrap", user.Username);
        Assert.Equal(0, user.IsActive);
        Assert.False(user.HasPassword);
        Assert.Equal(new long[]
            {
                20141103140000, 20141111113000, 20261105120000, 20261105130000, 20261204140000,
                20261204143000, 20261204150000, 20261204160000, 20261205100000, 20261205190000,
                20261205200000, 20261205210000, 20261206120000, 20261206130000, 20261206140000, 20261206160000
            },
            SqlMapper.Query<long>(connection, "SELECT Version FROM VersionInfo ORDER BY Version"));

        var routes = services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText);
        Assert.Equal("/health/live", Assert.Single(routes));
        foreach (var route in new[] { "/Account/Login", "/Administration/User", "/Services/Administration/User/List",
            "/DynamicData/UserData", "/Northwind/Order", "/BasicSamples", "/api/v1/Warehouse/List",
            "/api/v1/Warehouse/Retrieve", "/api/v1/Warehouse/Create", "/api/v1/Warehouse/Update",
            "/api/v1/Warehouse/Delete", "/openapi/warehouse-proof.json" })
        {
            using var absent = await client.GetAsync(route, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);
        }

        SqlMapper.Execute(connection, "UPDATE Users SET DisplayName = 'Persisted synthetic user' WHERE UserId = 1");
        await fixture.Host.DisposeAsync();

        await using var restarted = fixture.CreateHost();
        BootstrapMigrations.Apply(restarted.Services);
        using var restartedClient = restarted.CreateClient();
        using var restartedResponse = await restartedClient.GetAsync("/health/live", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, restartedResponse.StatusCode);
        var persisted = Assert.IsType<UserDefinition>(restarted.Services.GetRequiredService<IUserRetrieveService>().ById("1"));
        Assert.Equal("Persisted synthetic user", persisted.DisplayName);
    }
}
