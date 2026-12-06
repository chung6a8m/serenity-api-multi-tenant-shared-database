using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed partial class OperationCapabilityMatrixTests(AdministrationTwoRootsFixture fixture)
    : IClassFixture<AdministrationTwoRootsFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private static readonly string[] BearerOperations = ["GetMe", "ListSessions", "RevokeAllSessions", "RevokeSession"];
    private static readonly string[] WarehousePermissionNames = ["Read", "Create", "Update", "Delete"];
    private static readonly (string Name, string? WritePermission)[] WarehouseOperations =
        [("List", null), ("Retrieve", null), ("Lookup", null), ("Create", "Create"), ("Update", "Update"), ("Delete", "Delete")];

    [Fact]
    public async Task WarehouseCapabilitiesMatchEachPermissionSubsetAndProtocolScopeCombination()
    {
        // administration.read supplies the API audience in the case with no Warehouse scopes.
        var scopes = new[]
        {
            (Request: "administration.read", Read: false, Write: false),
            (Request: "warehouse.read", Read: true, Write: false),
            (Request: "warehouse.write", Read: false, Write: true),
            (Request: "warehouse.read warehouse.write", Read: true, Write: true)
        };
        var receipts = new List<CapabilityReceipt>();
        try
        {
            for (var mask = 0; mask < 1 << WarehousePermissionNames.Length; mask++)
            {
                var granted = WarehousePermissionNames.Where((_, index) => (mask & (1 << index)) != 0).ToArray();
                var user = await CreateUser(fixture, "warehouse-matrix", allowRead: false);
                await GrantPermissions(user.Id, granted.Select(name => "Warehouse:" + name));

                foreach (var scope in scopes)
                {
                    using var api = await SignIn(user, scope.Request);
                    var operations = await ReadOperations(api);
                    var expectedIds = BearerOperations.ToList();
                    var (id, version) = await SeedWarehouse(user.Id);
                    foreach (var (name, writePermission) in WarehouseOperations)
                    {
                        var allowed = scope.Read && granted.Contains("Read") &&
                            (writePermission is null || scope.Write && granted.Contains(writePermission));
                        var operation = "Warehouse" + name;
                        if (allowed)
                            expectedIds.Add(operation);
                        var payload = WarehousePayload(name, id, version);
                        using var response = await Post(api, "Warehouse/" + name, payload);
                        receipts.Add(await Measure("warehouse", $"permission-mask-{mask:D2}", scope.Request,
                            granted.Select(key => "Warehouse:" + key).ToArray(), operation, allowed, operations, response));
                        if (name == "Update" && response.StatusCode == HttpStatusCode.OK)
                        {
                            using var updated = await ReadJson(response);
                            version = updated.RootElement.GetProperty("Version").GetGuid();
                        }
                    }
                    Assert.Equal(expectedIds.Order(StringComparer.Ordinal), operations);
                }
            }
        }
        finally
        {
            WriteReceipt("warehouse.json", receipts);
        }
        Assert.All(receipts, AssertReceipt);
    }

    private static object WarehousePayload(string action, Guid id, Guid version) => action switch
    {
        "Retrieve" => new { EntityId = id },
        "Create" => new { Entity = new { Code = Guid.NewGuid().ToString("N")[..20], Name = "Matrix create" } },
        "Update" => new { EntityId = id, Version = version, Entity = new { Name = "Matrix update" } },
        "Delete" => new { EntityId = id, Version = version },
        _ => new { }
    };

    private async Task<(Guid Id, Guid Version)> SeedWarehouse(int owner)
    {
        var id = Guid.NewGuid();
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using var command = sql.CreateCommand();
        command.CommandText = """
            INSERT dbo.Warehouses (WarehouseId, Code, Name, ReadOwnerUserId)
            OUTPUT INSERTED.Version VALUES (@id, @code, 'Matrix warehouse', @owner);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@code", id.ToString("N")[..20]);
        command.Parameters.AddWithValue("@owner", owner);
        return (id, Assert.IsType<Guid>(await command.ExecuteScalarAsync(Cancellation)));
    }

    private async Task GrantPermissions(int id, IEnumerable<string> keys)
    {
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using var command = sql.CreateCommand();
        command.CommandText = "INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@id, @key, 1);";
        command.Parameters.AddWithValue("@id", id);
        var key = command.Parameters.Add("@key", System.Data.SqlDbType.NVarChar, 100);
        foreach (var permission in keys)
        {
            key.Value = permission;
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Cancellation));
        }
    }

    private async Task<HttpClient> SignIn(FixtureUser user, string scopes)
    {
        using var browser = fixture.CreateClient();
        var auth = AuthorizationRequest.Create(scope: scopes);
        var code = await GrantCode(browser, user, auth);
        using var exchange = await ExchangeCode(browser, code, auth.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var token = await ReadJson(exchange);
        var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            token.RootElement.GetProperty("access_token").GetString());
        return client;
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string endpoint, object payload) =>
        client.PostAsJsonAsync("/api/v1/" + endpoint, payload, JsonSerializerOptions.Default, Cancellation);

    private static async Task<string[]> ReadOperations(HttpClient client)
    {
        using var response = await client.GetAsync("/api/v1/me", Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var profile = await ReadJson(response);
        return profile.RootElement.GetProperty("Operations").EnumerateArray()
            .Select(value => Assert.IsType<string>(value.GetString())).ToArray();
    }

    private sealed record CapabilityReceipt(string Matrix, string Profile, string Scopes, string[] Permissions,
        string Operation, bool ExpectedCapability, bool Advertised, int ExpectedStatus, int ActualStatus,
        string? ExpectedError, string? ActualError);

    private static async Task<CapabilityReceipt> Measure(string matrix, string profile, string scopes, string[] permissions,
        string operation, bool allowed, string[] operations, HttpResponseMessage response,
        HttpStatusCode? expected = null, string? expectedError = null) =>
        new(matrix, profile, scopes, permissions, operation, allowed, operations.Contains(operation),
            (int)(expected ?? (allowed ? HttpStatusCode.OK : HttpStatusCode.Forbidden)), (int)response.StatusCode,
            expectedError, await ReadError(response));

    private static async Task<string?> ReadError(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "application/json")
            return null;
        using var body = await ReadJson(response);
        return body.RootElement.TryGetProperty("Error", out var error)
            && error.TryGetProperty("Code", out var code) ? code.GetString() : null;
    }

    private static void AssertReceipt(CapabilityReceipt receipt)
    {
        Assert.True(receipt.Advertised == receipt.ExpectedCapability &&
            receipt.ActualStatus == receipt.ExpectedStatus &&
            (receipt.ExpectedError is null || receipt.ActualError == receipt.ExpectedError),
            $"{receipt.Profile}, {receipt.Scopes}, {receipt.Operation}: capability {receipt.Advertised} " +
            $"(expected {receipt.ExpectedCapability}), HTTP {receipt.ActualStatus} {receipt.ActualError} " +
            $"(expected {receipt.ExpectedStatus} {receipt.ExpectedError}).");
    }

    private static void WriteReceipt(string name, IReadOnlyList<CapabilityReceipt> receipts)
    {
        var path = Environment.GetEnvironmentVariable("SAPI_CAPABILITY_MATRIX_DIR");
        if (string.IsNullOrWhiteSpace(path))
            return;
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, name),
            JsonSerializer.Serialize(receipts, new JsonSerializerOptions { WriteIndented = true }));
    }
}
