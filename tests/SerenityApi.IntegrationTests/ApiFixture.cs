using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serenity.Abstractions;
using SerenityApi.Authentication;
using System.Security.Claims;
using SerenityApi.Initialization;
using Xunit;

namespace SerenityApi.IntegrationTests;

public class ApiFixture : IAsyncLifetime
{
    private string? adminConnectionString;
    private bool databaseCreated;

    public string DatabaseName { get; } = $"SapiBootstrap_{Guid.NewGuid():N}";

    public string ConnectionString { get; private set; } = "";

    internal WebApplicationFactory<Program> Host { get; private set; } = null!;

    protected virtual bool EnableAuthentication => false;

    protected virtual long? BusinessMigrationVersion => null;

    public virtual async ValueTask InitializeAsync()
    {
        var serverConnection = Environment.GetEnvironmentVariable("SAPI_SQL_TEST_CONNECTION");
        if (string.IsNullOrWhiteSpace(serverConnection))
            throw new InvalidOperationException("Set SAPI_SQL_TEST_CONNECTION for a synthetic SQL Server with database creation rights.");

        var builder = new SqlConnectionStringBuilder(serverConnection) { InitialCatalog = "master" };
        adminConnectionString = builder.ConnectionString;

        await using var connection = new SqlConnection(adminConnectionString);
        await connection.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE [{DatabaseName}]";
        await command.ExecuteNonQueryAsync();
        databaseCreated = true;

        builder.InitialCatalog = DatabaseName;
        ConnectionString = builder.ConnectionString;
        await StartHostAsync();
    }

    public HttpClient CreateClient() => Host.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = EnableAuthentication ? new Uri("https://localhost") : new Uri("http://localhost")
    });

    protected virtual void ConfigureHost(IWebHostBuilder builder) { }

    protected virtual void ConfigureHostServices(IServiceCollection services) { }

    protected virtual Task ApplyAuthenticationMigrationsAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        AuthenticationMigration.ApplyAsync(services, cancellationToken);

    internal WebApplicationFactory<Program> CreateHost() =>
        new BootstrapHost(ConnectionString, EnableAuthentication, ConfigureHostServices, ConfigureHost);

    internal async Task RestartAsync(CancellationToken cancellationToken)
    {
        await Host.DisposeAsync();
        await StartHostAsync(cancellationToken);
    }

    private async Task StartHostAsync(CancellationToken cancellationToken = default)
    {
        Host = CreateHost();
        BootstrapMigrations.Apply(Host.Services, BusinessMigrationVersion);
        if (EnableAuthentication)
            await ApplyAuthenticationMigrationsAsync(Host.Services, cancellationToken);
    }

    private sealed class BootstrapHost(string connectionString, bool enableAuthentication,
        Action<IServiceCollection> configureHostServices, Action<IWebHostBuilder> configureHost) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Authentication:EnableProofClient", enableAuthentication ? "true" : "false");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default:ConnectionString"] = connectionString,
                    ["ConnectionStrings:Default:ProviderName"] = "Microsoft.Data.SqlClient"
                }));

            if (enableAuthentication)
            {
                // Query strings during the protocol exchange can contain authorization codes.
                builder.ConfigureLogging(logging => logging.ClearProviders());
                builder.ConfigureServices(services => services.Configure<MvcOptions>(options =>
                    options.Filters.Add(new WarehouseCallerFilter())));
            }

            configureHost(builder);
            builder.ConfigureServices(configureHostServices);
        }
    }

    private sealed class WarehouseCallerFilter : IActionFilter
    {
        public void OnActionExecuting(ActionExecutingContext context)
        {
            if (!context.HttpContext.Request.Path.Equals("/api/v1/Warehouse/List", StringComparison.OrdinalIgnoreCase))
                return;

            var user = context.HttpContext.RequestServices.GetRequiredService<IUserAccessor>().User;
            context.HttpContext.Response.Headers["X-Test-User-Id"] = user?.FindFirstValue(ClaimTypes.NameIdentifier);
            context.HttpContext.Response.Headers["X-Test-Username"] = user?.Identity?.Name;
        }

        public void OnActionExecuted(ActionExecutedContext context) { }
    }

    public virtual async ValueTask DisposeAsync()
    {
        try
        {
            if (Host is not null)
                await Host.DisposeAsync();
        }
        finally
        {
            if (databaseCreated)
            {
                using var fixtureConnection = new SqlConnection(ConnectionString);
                SqlConnection.ClearPool(fixtureConnection);
                await using var connection = new SqlConnection(adminConnectionString);
                await connection.OpenAsync();
                using var command = connection.CreateCommand();
                command.CommandText = $"ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{DatabaseName}];";
                await command.ExecuteNonQueryAsync();
            }
        }
    }
}

public class AuthenticationFixture : ApiFixture
{
    protected override bool EnableAuthentication => true;

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        using var seed = connection.CreateCommand();
        seed.CommandText = """
            INSERT INTO dbo.Warehouses (WarehouseId, Code, Name)
            VALUES ('00000000-0000-4000-8000-000000000001', 'SAPI-DEMO', 'Synthetic Warehouse');
            """;
        await seed.ExecuteNonQueryAsync();
    }
}
