using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Server;
using SerenityApi.Authentication;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class ManagedClientLifecycleTests(ManagedClientAuthenticationFixture fixture)
    : IClassFixture<ManagedClientAuthenticationFixture>
{
    private const string WritePath = "/api/v1/Warehouse/Create";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ManagedHostCannotExposeTenantProof()
    {
        var inventory = EndpointInventoryTests.Routes(fixture.Host.Services);
        Assert.Equal(EndpointInventoryTests.DevelopmentProofRoutes.Where(route => !route.Contains(" /openapi/", StringComparison.Ordinal)), inventory);
        TenantAuthorityTests.RecordReceipt("managed-routes", "route-inventory", inventory);
        using var client = fixture.CreateClient();
        foreach (var path in new[] { "/api/v2/tenant-context", "/api/v2/me", "/api/v2/Warehouse/Lookup", "/api/v2/Warehouse/Create",
            "/api/v2/Administration/Role/Reference", "/openapi/api-v2.json", "/Services/Administration/User/List",
            "/DynamicData/UserData", "/DynJS.axd/Lookup.Warehouse-Warehouse.js", "/File/Upload", "/Administration/User", "/api/v2/Warehouse/Export" })
        {
            using var get = await client.GetAsync(path, Cancellation);
            using var post = await client.PostAsync(path, null, Cancellation);
            Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        }
        await using var misconfigured = fixture.Host.WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:EnableTenantProof", "true"));
        var error = Assert.Throws<InvalidOperationException>(() => misconfigured.CreateClient());
        Assert.Equal("Tenant proof requires the isolated Development proof profile.", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegistrationRaceCannotCommitOldGenerationWrite(bool writeOwnsLock)
    {
        await fixture.ReconcileAsync(enabled: true, Cancellation);
        var user = await CreateUser(fixture, "managed-writer", allowRead: true);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using (var grant = connection.CreateCommand())
        {
            grant.CommandText = "INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@id, 'Warehouse:Create', 1)";
            grant.Parameters.AddWithValue("@id", user.Id);
            await grant.ExecuteNonQueryAsync(Cancellation);
        }

        var barrier = new ActionBarrier(WritePath, writeOwnsLock);
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<MvcOptions>(options => options.Filters.Add(barrier))));
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var request = AuthorizationRequest.Create(clientId: ManagedClientAuthenticationFixture.ClientId,
            redirectUri: ManagedClientAuthenticationFixture.Callback, scope: "warehouse.read warehouse.write offline_access");
        var code = await GrantCode(client, user, request);
        using var exchange = await ExchangeCode(client, code, request.Verifier,
            ManagedClientAuthenticationFixture.ClientId, ManagedClientAuthenticationFixture.Callback);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var tokens = JsonDocument.Parse(await exchange.Content.ReadAsStreamAsync(Cancellation));
        var accessToken = tokens.RootElement.GetProperty("access_token").GetString();

        var warehouseCode = Guid.NewGuid().ToString("N");
        using var create = new HttpRequestMessage(HttpMethod.Post, WritePath)
        {
            Content = JsonContent.Create(new { Entity = new { Code = warehouseCode, Name = "Synthetic" } },
                options: JsonSerializerOptions.Default)
        };
        create.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var write = client.SendAsync(create, Cancellation);
        try
        {
            var first = await Task.WhenAny(barrier.Arrived.Task, write).WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
            Assert.Same(barrier.Arrived.Task, first);
            if (writeOwnsLock)
            {
                await AssertRegistryWriteLockedAsync();
            }
            else
            {
                await fixture.ReconcileAsync(enabled: false, Cancellation);
            }
        }
        finally
        {
            barrier.Release.TrySetResult();
        }

        using var result = await write;
        Assert.Equal(writeOwnsLock ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, result.StatusCode);
        if (writeOwnsLock)
            await fixture.ReconcileAsync(enabled: false, Cancellation);
        using var check = connection.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM dbo.Warehouses WHERE Code = @code;";
        check.Parameters.AddWithValue("@code", warehouseCode);
        Assert.Equal(writeOwnsLock ? 1 : 0, await check.ExecuteScalarAsync(Cancellation));
    }

    [Theory]
    [InlineData("authorize")]
    [InlineData("code")]
    [InlineData("refresh")]
    public async Task ManagedIssuanceHoldsGenerationUntilProtocolCommit(string transition)
    {
        await fixture.ReconcileAsync(enabled: true, Cancellation);
        var user = await CreateUser(fixture, "managed-issuer", allowRead: true);
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var armed = false;
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddOpenIddict().AddServer(options =>
                options.AddEventHandler<OpenIddictServerEvents.ProcessSignInContext>(handler => handler
                    .SetOrder(OpenIddictServerHandlers.RedeemTokenEntry.Descriptor.Order - 250)
                    .UseInlineHandler(async context =>
                    {
                        if (!Volatile.Read(ref armed))
                            return;
                        arrived.TrySetResult();
                        await release.Task.WaitAsync(context.CancellationToken);
                    })))));
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var request = AuthorizationRequest.Create(clientId: ManagedClientAuthenticationFixture.ClientId,
            redirectUri: ManagedClientAuthenticationFixture.Callback, scope: "warehouse.read offline_access");

        async Task CheckLockAsync(Task operation)
        {
            try
            {
                var first = await Task.WhenAny(arrived.Task, operation).WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
                if (first == operation)
                    await operation;
                Assert.Same(arrived.Task, first);
                await AssertRegistryWriteLockedAsync();
            }
            finally
            {
                release.TrySetResult();
            }
        }

        string code;
        if (transition == "authorize")
        {
            Volatile.Write(ref armed, true);
            var authorization = GrantCode(client, user, request);
            await CheckLockAsync(authorization);
            code = await authorization;
            await fixture.ReconcileAsync(enabled: false, Cancellation);
            await fixture.ReconcileAsync(enabled: true, Cancellation);
            using var stale = await ExchangeCode(client, code, request.Verifier,
                ManagedClientAuthenticationFixture.ClientId, ManagedClientAuthenticationFixture.Callback);
            Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
            return;
        }

        code = await GrantCode(client, user, request);
        Volatile.Write(ref armed, transition == "code");
        var exchange = ExchangeCode(client, code, request.Verifier,
            ManagedClientAuthenticationFixture.ClientId, ManagedClientAuthenticationFixture.Callback);
        if (transition == "code")
            await CheckLockAsync(exchange);
        using var issued = await exchange;
        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        var access = await ReadTokenAsync(issued, "access_token");
        if (transition == "refresh")
        {
            var refresh = await ReadTokenAsync(issued, "refresh_token");
            Volatile.Write(ref armed, true);
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = ManagedClientAuthenticationFixture.ClientId,
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refresh
            });
            var rotation = client.PostAsync("/connect/token", form, Cancellation);
            await CheckLockAsync(rotation);
            using var renewed = await rotation;
            Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
            access = await ReadTokenAsync(renewed, "access_token");
        }

        await fixture.ReconcileAsync(enabled: false, Cancellation);
        await fixture.ReconcileAsync(enabled: true, Cancellation);
        using var me = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        me.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        using var response = await client.SendAsync(me, Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task FailedOfficialCleanupCannotRestoreDisabledGeneration()
    {
        await fixture.ReconcileAsync(enabled: true, Cancellation);
        var user = await CreateUser(fixture, "managed-cleanup", allowRead: true);
        using var client = fixture.CreateClient();
        var authorization = AuthorizationRequest.Create(clientId: ManagedClientAuthenticationFixture.ClientId,
            redirectUri: ManagedClientAuthenticationFixture.Callback, scope: "warehouse.read offline_access");
        var code = await GrantCode(client, user, authorization);
        using var exchange = await ExchangeCode(client, code, authorization.Verifier,
            ManagedClientAuthenticationFixture.ClientId, ManagedClientAuthenticationFixture.Callback);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        var access = await ReadTokenAsync(exchange, "access_token");

        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var database = services.GetRequiredService<AuthDbContext>();
        var subject = user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var familyId = await database.TokenFamilies.Where(row => row.Subject == subject)
            .Select(row => row.Id).SingleAsync(Cancellation);
        await database.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER auth.ManagedProofCleanupFailure ON auth.OpenIddictTokens AFTER UPDATE AS
                THROW 51001, 'Synthetic token cleanup failure', 1;
            """, Cancellation);
        try
        {
            await fixture.ReconcileAsync(enabled: false, Cancellation);
            var cleanup = services.GetRequiredService<TokenFamilyCleanup>();
            await cleanup.RunAsync(familyId, Cancellation);
            var pending = await database.TokenFamilies.AsNoTracking().SingleAsync(row => row.Id == familyId, Cancellation);
            Assert.NotNull(pending.RevokedAt);
            Assert.True(pending.CleanupAttempts > 0);
            Assert.Null(pending.CleanupCompletedAt);
        }
        finally
        {
            await database.Database.ExecuteSqlRawAsync("DROP TRIGGER auth.ManagedProofCleanupFailure;", CancellationToken.None);
        }

        await fixture.ReconcileAsync(enabled: true, Cancellation);
        using var me = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        me.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        using var response = await client.SendAsync(me, Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await using var retry = fixture.Host.Services.CreateAsyncScope();
        await retry.ServiceProvider.GetRequiredService<TokenFamilyCleanup>().RunAsync(familyId, Cancellation);
        var completed = await database.TokenFamilies.AsNoTracking().SingleAsync(row => row.Id == familyId, Cancellation);
        Assert.NotNull(completed.CleanupCompletedAt);
    }

    [Fact]
    public async Task MeUsesCurrentClientPolicyAfterBearerAuthentication()
    {
        await fixture.ReconcileAsync(enabled: true, Cancellation);
        var user = await CreateUser(fixture, "managed-me", allowRead: true);
        using var client = fixture.CreateClient();
        var authorization = AuthorizationRequest.Create(clientId: ManagedClientAuthenticationFixture.ClientId,
            redirectUri: ManagedClientAuthenticationFixture.Callback, scope: "warehouse.read");
        var code = await GrantCode(client, user, authorization);
        using var exchange = await ExchangeCode(client, code, authorization.Verifier,
            ManagedClientAuthenticationFixture.ClientId, ManagedClientAuthenticationFixture.Callback);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        var access = await ReadTokenAsync(exchange, "access_token");

        const string mePath = "/api/v1/me";
        var barrier = new ActionBarrier(mePath, afterAction: false);
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<MvcOptions>(options => options.Filters.Add(barrier))));
        using var api = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(HttpMethod.Get, mePath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        var response = api.SendAsync(request, Cancellation);
        try
        {
            var first = await Task.WhenAny(barrier.Arrived.Task, response).WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
            Assert.Same(barrier.Arrived.Task, first);
            await fixture.ReconcileAsync(enabled: false, Cancellation);
        }
        finally
        {
            barrier.Release.TrySetResult();
        }
        using var denied = await response;
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.True(denied.Headers.CacheControl?.NoStore);
    }

    private static async Task<string> ReadTokenAsync(HttpResponseMessage response, string property)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(Cancellation));
        return json.RootElement.GetProperty(property).GetString()!;
    }

    private async Task AssertRegistryWriteLockedAsync()
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var probe = connection.CreateCommand();
        probe.CommandText = """
            SET LOCK_TIMEOUT 0;
            SELECT Generation FROM auth.ManagedClients WITH (XLOCK, HOLDLOCK)
            WHERE ClientId = @id;
            """;
        probe.Parameters.AddWithValue("@id", ManagedClientAuthenticationFixture.ClientId);
        var exception = await Assert.ThrowsAsync<SqlException>(() => probe.ExecuteScalarAsync(Cancellation));
        Assert.Equal(1222, exception.Number);
    }

    internal sealed class ActionBarrier(string path, bool afterAction) : IAsyncActionFilter, IOrderedFilter
    {
        public int Order => int.MaxValue;
        public TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            if (!context.HttpContext.Request.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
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

public class ManagedClientAuthenticationFixture : AuthenticationFixture
{
    internal const string ClientId = "managed-writer";
    internal const string Callback = "https://managed.example.test/callback";
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("sapi-managed-test-");
    private readonly Dictionary<string, string?> settings = new()
    {
        ["Authentication:EnableProofClient"] = "false",
        ["Authentication:EnableManagedHost"] = "true",
        ["Authentication:Clients:0:ClientId"] = ClientId,
        ["Authentication:Clients:0:Kind"] = "Web",
        ["Authentication:Clients:0:RedirectUris:0"] = Callback,
        ["Authentication:Clients:0:AllowRefresh"] = "true",
        ["Authentication:Clients:0:AllowedScopes:0"] = "warehouse.read",
        ["Authentication:Clients:0:AllowedScopes:1"] = "warehouse.write",
        ["Authentication:Keys:DataProtection:ApplicationName"] = "SapiManagedTest",
        ["Authentication:Keys:DataProtection:AllowCreateKeyRing"] = "true"
    };

    public ManagedClientAuthenticationFixture() : this(enableAdministration: false)
    {
    }

    protected ManagedClientAuthenticationFixture(bool enableAdministration)
    {
        if (enableAdministration)
        {
            settings["Authentication:Clients:0:AllowedScopes:2"] = "administration.read";
            settings["Authentication:Clients:0:AllowedScopes:3"] = "administration.write";
            settings["PermissionService:SuperAdmins"] = "ManagedAdminRoot";
        }
        settings["Authentication:Keys:DataProtection:Directory"] = directory.FullName;
        AddCertificate("Signing", X509KeyUsageFlags.DigitalSignature);
        AddCertificate("Encryption", X509KeyUsageFlags.KeyEncipherment);
        AddCertificate("DataProtection:Certificates", X509KeyUsageFlags.KeyEncipherment);
    }

    protected override void ConfigureHost(IWebHostBuilder builder)
    {
        foreach (var (key, value) in settings)
            builder.UseSetting(key, value);
    }

    protected override async Task ApplyAuthenticationMigrationsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await AuthenticationMigration.ApplyAsync(services, cancellationToken, seedProofClients: false);
        await ReconcileAsync(services, enabled: true, cancellationToken);
    }

    internal Task ReconcileAsync(bool enabled, CancellationToken cancellationToken) =>
        ReconcileAsync(Host.Services, enabled, cancellationToken);

    private async Task ReconcileAsync(IServiceProvider services, bool enabled, CancellationToken cancellationToken)
    {
        var desired = new ConfigurationBuilder().AddInMemoryCollection(settings)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Authentication:Clients:0:Enabled"] = enabled.ToString()
            }).Build();
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ManagedClientReconciler>()
            .RunAsync(ManagedClientRegistration.ReadManifest(desired), apply: true, adopt: null, cancellationToken);
    }

    private void AddCertificate(string setting, X509KeyUsageFlags usage)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=SAPI synthetic", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(7));
        var path = Path.Combine(directory.FullName, certificate.Thumbprint + ".pfx");
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, password));
        settings["Authentication:Keys:" + setting + ":0:Path"] = path;
        settings["Authentication:Keys:" + setting + ":0:Password"] = password;
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
