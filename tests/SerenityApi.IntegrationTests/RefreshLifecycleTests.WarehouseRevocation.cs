using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class RefreshLifecycleTests
{
    private const string WarehouseCreatePath = "/api/v1/Warehouse/Create";

    [Theory]
    [InlineData("/revoke")]
    [InlineData("/revoke-all")]
    public async Task WarehouseCreateRechecksCommittedRevocationInsideBusinessTransaction(string revokeAction)
    {
        fixture.Clock.Reset();
        var caller = await CreateWarehouseWriter();
        var barrier = new WarehouseWriteBarrier(afterAction: false);
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<MvcOptions>(options => options.Filters.Add(barrier))));
        using var browser = CreateBrowser(host);
        using var api = CreateBrowser(host);
        var credentials = await SignInBrowser(browser, api, caller, WarehouseAuthorizationRequest());
        var family = Assert.Single(await ReadSessions(api, credentials.AccessToken)).Id;
        var code = Guid.NewGuid().ToString("N");

        var write = CreateWarehouse(api, credentials.AccessToken, code);
        try
        {
            await WaitForWarehouseBarrier(barrier, write);
            using var revocation = revokeAction == "/revoke"
                ? await RevokeFamily(api, credentials.AccessToken, family)
                : await SendSessionRequest(api, HttpMethod.Post, revokeAction, credentials.AccessToken, JsonContent.Create(new { }));
            Assert.Equal(HttpStatusCode.OK, revocation.StatusCode);
        }
        finally
        {
            barrier.Release.TrySetResult();
        }

        using var response = await write;
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
        Assert.Contains("error=\"invalid_token\"", challenge.Parameter);
        Assert.Equal(0, await CountWarehouseByCode(code));
    }

    [Fact]
    public async Task WarehouseCreateKeepsAccountAndFamilyLocksUntilBusinessCommit()
    {
        fixture.Clock.Reset();
        var caller = await CreateWarehouseWriter();
        var barrier = new WarehouseWriteBarrier(afterAction: true);
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<MvcOptions>(options => options.Filters.Add(barrier))));
        using var browser = CreateBrowser(host);
        using var api = CreateBrowser(host);
        var credentials = await SignInBrowser(browser, api, caller, WarehouseAuthorizationRequest());
        var family = Assert.Single(await ReadSessions(api, credentials.AccessToken)).Id;
        var code = Guid.NewGuid().ToString("N");

        var write = CreateWarehouse(api, credentials.AccessToken, code);
        try
        {
            await WaitForWarehouseBarrier(barrier, write);
            await AssertWriteLockBlockedByWarehouse("""
                SELECT SecurityRevision FROM dbo.Users WITH (XLOCK, HOLDLOCK, ROWLOCK) WHERE UserId = @id
                """, caller.Id);
            await AssertWriteLockBlockedByWarehouse("""
                SELECT RevokedAt FROM auth.TokenFamilies WITH (XLOCK, HOLDLOCK, ROWLOCK) WHERE Id = @id
                """, family);
        }
        finally
        {
            barrier.Release.TrySetResult();
        }

        using var created = await write;
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal(1, await CountWarehouseByCode(code));
        using var revoked = await RevokeFamily(api, credentials.AccessToken, family);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        using var subsequent = await CreateWarehouse(api, credentials.AccessToken, Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.Unauthorized, subsequent.StatusCode);
        Assert.Equal(1, await CountWarehouseByCode(code));
    }

    private static AuthorizationRequest WarehouseAuthorizationRequest() =>
        AuthorizationRequest.Create(clientId: ClientId, redirectUri: Callback,
            scope: "warehouse.read warehouse.write offline_access");

    private static async Task WaitForWarehouseBarrier(WarehouseWriteBarrier barrier, Task<HttpResponseMessage> write)
    {
        var first = await Task.WhenAny(barrier.Arrived.Task, write)
            .WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
        if (first == write)
        {
            using var response = await write;
            Assert.Fail($"Warehouse Create returned {(int)response.StatusCode} before reaching the transaction barrier.");
        }
    }

    private async Task<FixtureUser> CreateWarehouseWriter()
    {
        var caller = await CreateUser(fixture, "warehouse-write-revoke", allowRead: true);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var grant = connection.CreateCommand();
        grant.CommandText = """
            INSERT INTO dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@id, 'Warehouse:Create', 1);
            """;
        grant.Parameters.AddWithValue("@id", caller.Id);
        await grant.ExecuteNonQueryAsync(Cancellation);
        return caller;
    }

    private static async Task<HttpResponseMessage> CreateWarehouse(HttpClient api, string accessToken, string code)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, WarehouseCreatePath)
        {
            Content = JsonContent.Create(new { Entity = new { Code = code, Name = "Synthetic Warehouse" } },
                options: JsonSerializerOptions.Default)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await api.SendAsync(request, Cancellation);
    }

    private async Task<int> CountWarehouseByCode(string code)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM dbo.Warehouses WHERE Code = @code";
        command.Parameters.AddWithValue("@code", code);
        return Assert.IsType<int>(await command.ExecuteScalarAsync(Cancellation));
    }

    private async Task AssertWriteLockBlockedByWarehouse(string sql, object id)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var command = connection.CreateCommand();
        command.CommandText = "SET LOCK_TIMEOUT 0; " + sql;
        command.Parameters.AddWithValue("@id", id);
        var failure = await Assert.ThrowsAsync<SqlException>(() => command.ExecuteScalarAsync(Cancellation));
        Assert.Equal(1222, failure.Number);
    }

    private sealed class WarehouseWriteBarrier(bool afterAction) : IAsyncActionFilter, IOrderedFilter
    {
        // Execute inside ServiceEndpoint's controller filter so the after-action barrier
        // runs after the native handler returns but before ServiceEndpoint commits the UnitOfWork.
        public int Order => int.MaxValue;
        public TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            if (!context.HttpContext.Request.Path.Equals(WarehouseCreatePath, StringComparison.OrdinalIgnoreCase))
            {
                await next();
                return;
            }

            if (afterAction)
            {
                var result = await next();
                if (result.Exception is not null || result.Canceled)
                    return;
            }

            Arrived.TrySetResult();
            await Release.Task.WaitAsync(context.HttpContext.RequestAborted);

            if (!afterAction)
                await next();
        }
    }
}
