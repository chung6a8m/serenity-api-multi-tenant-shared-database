using SerenityApi.Administration;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;
using Serenity.Extensions;
using Serenity.Extensions.DependencyInjection;
using SerenityApi.Authentication;
using SerenityApi.Initialization;
using SerenityApi.Warehouse;
using System.Data.Common;

namespace SerenityApi;

public partial class Program
{
    public static async Task Main(string[] args)
    {
        const string migrateCommand = "--migrate";
        const string exportCommand = "--export-openapi";
        const string reconcileCommand = "--reconcile-clients";
        var reconcile = args is [reconcileCommand, ..];
        var reconcileApply = reconcile && args is [_, "apply", ..];
        if (reconcile && args is not [_, "plan" or "apply", ..])
            throw new ArgumentException("--reconcile-clients requires plan or apply.");
        var adoptLegacy = reconcile && args is [_, _, "--adopt-legacy", ..];
        var bootstrap = args is ["--bootstrap-admin", ..];
        var migrateTenantWarehouse = args is ["--migrate-tenant-warehouse", ..];
        var migrate = migrateTenantWarehouse || args is [migrateCommand, ..];
        var exportTenant = args is ["--export-openapi-v2", ..];
        var export = exportTenant || args is [exportCommand, ..];
        if (export && args.Length < 2)
            throw new ArgumentException("--export-openapi requires an output file.");
        var builder = WebApplication.CreateBuilder(migrate || bootstrap ? args[1..] : reconcile || export ? args[(adoptLegacy ? 3 : 2)..] : args);
        DbProviderFactories.RegisterFactory("Microsoft.Data.SqlClient", SqlClientFactory.Instance);
        builder.Services.AddBootstrapServices(builder.Configuration);
        var proofEnabled = builder.Environment.IsDevelopment() &&
            builder.Configuration.GetValue<bool>("Authentication:EnableProofClient");
        var managedEnabled = builder.Configuration.GetValue<bool>("Authentication:EnableManagedHost");
        var tenantProofEnabled = builder.Configuration.GetValue<bool>(TenantProof.EnabledSetting);
        if (tenantProofEnabled && (!proofEnabled || managedEnabled))
            throw new InvalidOperationException("Tenant proof requires the isolated Development proof profile.");
        var warehouseCutoverEnabled = builder.Configuration.GetValue<bool>(TenantWarehouseCutover.Setting);
        if (warehouseCutoverEnabled && !tenantProofEnabled || migrateTenantWarehouse && !warehouseCutoverEnabled)
            throw new InvalidOperationException("Warehouse tenant cutover requires the isolated Development tenant proof profile.");

        if (managedEnabled && proofEnabled)
            throw new InvalidOperationException("Choose one authentication host profile.");
        using var managedKeys = managedEnabled
            ? ManagedAuthenticationKeys.Load(builder.Configuration.GetSection("Authentication:Keys")) : null;
        var managedClients = managedEnabled ? ManagedClientRegistration.ReadManifest(builder.Configuration) : null;
        var ingress = IngressForwarding.Read(builder.Configuration, managedEnabled);
        var administrationEnabled = managedClients?.Values.Any(client => client.Enabled &&
            client.AllowedScopes.Any(ProofAuthentication.IsAdministrationScope)) == true;
        var administrationWritesEnabled = managedClients?.Values.Any(client => client.Enabled &&
            client.AllowedScopes.Contains(ProofAuthentication.AdministrationReadScope) &&
            client.AllowedScopes.Contains(ProofAuthentication.AdministrationWriteScope)) == true;
        if ((reconcile || bootstrap) && !managedEnabled)
            throw new InvalidOperationException("This operator command requires the managed host profile.");
        var authenticationEnabled = proofEnabled || managedEnabled;
        if (exportTenant && !tenantProofEnabled || export && !proofEnabled)
            throw new InvalidOperationException("OpenAPI export requires the Development authentication proof profile.");
        if (authenticationEnabled)
        {
            builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
            builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.None);
            builder.Logging.AddFilter("Microsoft.AspNetCore.Diagnostics", LogLevel.None);
            builder.Logging.AddFilter("Microsoft.AspNetCore.HttpLogging", LogLevel.None);
            builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
            builder.Logging.AddFilter("OpenIddict", LogLevel.None);
            builder.Logging.AddFilter("Microsoft.IdentityModel", LogLevel.None);
            builder.Services.AddSingleton<OperationsHealth>();
            builder.Services.AddProofAuthentication(managedKeys, proofEnabled, managedClients, tenantProofEnabled, warehouseCutoverEnabled);
        }

        await using var app = builder.Build();
        if (migrate)
        {
            if (migrateTenantWarehouse)
                BootstrapMigrations.ApplyTenantWarehouseCutover(app.Services);
            else
                BootstrapMigrations.Apply(app.Services);
            if (authenticationEnabled)
                await AuthenticationMigration.ApplyAsync(app.Services, seedProofClients: proofEnabled);
            return;
        }

        if (bootstrap)
        {
            var root = app.Services.GetRequiredService<AdministrationBootstrap>();
            var created = root.Apply(AdministrationBootstrap.ReadPassword);
            Console.WriteLine(created ? "Configured root credential initialized." : "Configured root is already initialized.");
            return;
        }

        if (administrationEnabled)
            AdministrationBootstrap.ConfiguredNames(app.Services.GetRequiredService<IOptions<PermissionServiceOptions>>().Value);

        if (reconcile)
        {
            var adopt = adoptLegacy ? builder.Configuration["Authentication:Client:Id"]
                ?? throw new InvalidOperationException("Legacy adoption requires Authentication:Client.") : null;
            await using var scope = app.Services.CreateAsyncScope();
            var reconciler = scope.ServiceProvider.GetRequiredService<ManagedClientReconciler>();
            var changes = await reconciler.RunAsync(managedClients!, reconcileApply, adopt, CancellationToken.None);
            foreach (var change in changes)
                Console.WriteLine($"{change.Action} {change.ClientId} generation {change.Generation}");
            return;
        }

        var administrationRoot = administrationEnabled ? app.Services.GetRequiredService<AdministrationBootstrap>() : null;
        managedKeys?.ValidateKeyRing(app.Services);
        RowFieldsProvider.SetDefaultFrom(app.Services);
        app.InitializeLocalTexts();
        if (ingress is not null)
        {
            ingress.Use(app);
            app.UseRouting();
        }
        if (authenticationEnabled)
        {
            var operationsHealth = app.Services.GetRequiredService<OperationsHealth>();
            app.UseApiHttpBoundary();
            app.Use(async (context, next) =>
            {
                if (!context.Request.IsHttps)
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    return;
                }

                if (managedKeys is not null && (!managedKeys.ActiveCertificatesAreValid() ||
                    (context.Request.Path.StartsWithSegments("/Account") ||
                        context.Request.Path.StartsWithSegments("/connect/authorize")) &&
                    !operationsHealth.KeysReady(managedKeys, app.Services)))
                {
                    context.Response.Headers.CacheControl = "no-store";
                    context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                    return;
                }

                try
                {
                    if (administrationRoot is not null &&
                        (context.Request.Path.StartsWithSegments("/connect") ||
                         context.Request.Path.StartsWithSegments("/api/v1/Administration")) &&
                        !await administrationRoot.IsReadyAsync(context.RequestAborted))
                    {
                        context.Response.Headers.CacheControl = "no-store";
                        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                        return;
                    }

                    await next(context);
                }
                catch (Exception exception) when (!context.Response.HasStarted && !ApiHttpBoundary.AppliesTo(context) &&
                    !context.RequestAborted.IsCancellationRequested)
                {
                    var unavailable = exception is SecurityAuthorityUnavailableException ||
                        SecurityAuthorityUnavailableException.IsSqlFailure(exception);
                    app.Logger.LogWarning("Authentication request {TraceId} failed with {FailureCategory}.",
                        context.TraceIdentifier, unavailable ? "SecurityAuthorityUnavailable" : exception.GetType().Name);
                    context.Response.Headers.CacheControl = "no-store";
                    context.Response.StatusCode = unavailable ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status500InternalServerError;
                    await context.Response.WriteAsJsonAsync(new { error = unavailable ? "temporarily_unavailable" : "server_error" },
                        context.RequestAborted);
                }

                var endpoint = (context.GetEndpoint() as Microsoft.AspNetCore.Routing.RouteEndpoint)?.RoutePattern.RawText?.TrimStart('/');
                if (endpoint?.StartsWith("Account/", StringComparison.OrdinalIgnoreCase) == true ||
                    endpoint?.StartsWith("connect/", StringComparison.OrdinalIgnoreCase) == true)
                {
                    app.Logger.LogInformation("Authentication endpoint {Endpoint} returned {StatusCode} for request {TraceId}.",
                        endpoint, context.Response.StatusCode, context.TraceIdentifier);
                }
            });
            if (managedEnabled)
                app.Use(ManagedClientGuard.CorsAsync);
            app.UseCors();
        }

        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/health/live", (HttpContext context) => OperationsHealth.ProbeResponse(context, true)).ShortCircuit();
        if (authenticationEnabled)
        {
            app.MapGet("/health/ready", async (HttpContext context, OperationsHealth health) =>
            {
                var ready = await health.DatabaseReadyAsync(proofEnabled || administrationEnabled,
                    proofEnabled || administrationWritesEnabled, tenantProofEnabled, warehouseCutoverEnabled, context.RequestAborted);
                if (ready && managedKeys is not null)
                    ready = health.KeysReady(managedKeys, app.Services);
                if (ready && managedEnabled)
                    ready = await health.ManagedClientReadyAsync(
                        context.RequestServices.GetRequiredService<ManagedClientRegistry>(), context.RequestAborted);
                if (ready && administrationRoot is not null)
                {
                    try
                    {
                        ready = await administrationRoot.IsReadyAsync(context.RequestAborted);
                    }
                    catch (SecurityAuthorityUnavailableException)
                    {
                        ready = false;
                    }
                }
                return OperationsHealth.ProbeResponse(context, ready);
            }).ShortCircuit();
            app.MapControllers();
        }
        if (tenantProofEnabled)
        {
            app.MapGet(TenantProof.Endpoint, (ITenantContext tenant) =>
                Results.Json(new { tenant.TenantId, tenant.UserId }, JSON.Defaults.Strict))
                .WithMetadata(new TenantProof.TenantProofEndpoint())
                .RequireAuthorization(TenantProof.Policy)
                .RequireCors(ProofAuthentication.TenantReadCorsPolicy)
                .ExcludeFromDescription();
            app.MapGet(TenantMe.Path, TenantMe.GetAsync)
                .WithMetadata(new TenantProof.TenantProofEndpoint())
                .RequireAuthorization(TenantProof.Policy)
                .RequireCors(ProofAuthentication.TenantReadCorsPolicy)
                .ExcludeFromDescription();
            app.MapGet("/openapi/api-v2.json", () =>
                Results.Text(ApiOpenApiDocument.BuildTenantJson(app, warehouseCutoverEnabled), "application/json"));
        }
        if (proofEnabled)
        {
            app.MapGet("/openapi/warehouse-proof.json", () => Results.Stream(
                typeof(Program).Assembly.GetManifestResourceStream("WarehouseProof.OpenApi")!, "application/json"));
            if (!warehouseCutoverEnabled)
                app.MapGet("/openapi/api-v1.json", async () =>
                    Results.Text(await ApiOpenApiDocument.BuildJsonAsync(app), "application/json"));
        }
        if (export)
        {
            await File.WriteAllTextAsync(args[1], exportTenant
                ? ApiOpenApiDocument.BuildTenantJson(app, warehouseCutoverEnabled)
                : await ApiOpenApiDocument.BuildJsonAsync(app));
            return;
        }
        await app.RunAsync();
    }
}
