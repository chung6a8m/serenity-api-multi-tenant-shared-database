using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using SerenityApi.Initialization;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class WarehouseReadScopeUpgradeTests(PreWarehouseReadScopeFixture fixture)
    : IClassFixture<PreWarehouseReadScopeFixture>
{
    [Fact]
    public async Task ForwardMigrationPreservesVisibilityOfExistingWarehouse()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid();
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COL_LENGTH('dbo.Warehouses', 'ReadOwnerUserId');";
        Assert.Equal(DBNull.Value, await command.ExecuteScalarAsync(cancellationToken));

        command.CommandText = """
            INSERT INTO dbo.Warehouses (WarehouseId, Code, Name)
            VALUES (@id, 'LK-LEGACY', 'Legacy Shared Warehouse');
            """;
        command.Parameters.AddWithValue("@id", id);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(cancellationToken));

        BootstrapMigrations.Apply(fixture.Host.Services);
        command.CommandText = "SELECT ReadOwnerUserId FROM dbo.Warehouses WHERE WarehouseId = @id;";
        Assert.Equal(DBNull.Value, await command.ExecuteScalarAsync(cancellationToken));

        var reader = await AuthenticationProofTests.CreateUser(fixture, "lookup-upgrade", allowRead: true);
        using var browser = fixture.CreateClient();
        var token = await AuthenticationProofTests.GrantAccessToken(browser, reader);
        using var api = fixture.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/Warehouse/Lookup")
        {
            Content = JsonContent.Create(new { })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await api.SendAsync(request, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await AuthenticationProofTests.ReadJson(response);
        var item = Assert.Single(body.RootElement.GetProperty("Entities").EnumerateArray());
        Assert.Equal(id, item.GetProperty("WarehouseId").GetGuid());
        Assert.Equal("Legacy Shared Warehouse", item.GetProperty("Name").GetString());
    }
}

public sealed class PreWarehouseReadScopeFixture : ApiFixture
{
    protected override bool EnableAuthentication => true;

    protected override long? BusinessMigrationVersion => 20261204150000;
}
