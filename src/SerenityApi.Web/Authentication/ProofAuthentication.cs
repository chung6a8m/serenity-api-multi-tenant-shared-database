using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Net.Http.Headers;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Validation;
using OpenIddict.Validation.AspNetCore;
using SerenityApi.Initialization;
using SerenityApi.Warehouse;
using Serenity.Extensions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.Authentication;

internal static class ProofAuthentication
{
    internal const string ClientId = "sapi-proof";
    internal const string RedirectUri = "https://client.example.test/callback";
    internal const string WebProbeClientId = "sapi-web-probe";
    internal const string WebProbeOrigin = "http://127.0.0.1:4173";
    internal const string WebProbeRedirectUri = WebProbeOrigin + "/callback";
    internal const string WebProbeCorsPolicy = "WebProbe";
    internal const string TokenCorsPolicy = "WebProbeToken";
    internal const string SessionCorsPolicy = "WebProbeSessions";
    internal const string TenantReadCorsPolicy = "WebProbeTenantReads";
    internal const string DotNetProbeClientId = "sapi-dotnet-probe";
    internal const string DotNetProbeRedirectUri = "http://127.0.0.1:4174/callback";
    internal const string WarehouseAudience = "warehouse-api";
    internal const string WarehouseScope = "warehouse.read";
    internal const string WarehouseWriteScope = "warehouse.write";
    internal const string AdministrationReadScope = "administration.read";
    internal const string AdministrationWriteScope = "administration.write";

    internal static bool IsApiScope(string scope) => scope is WarehouseScope or WarehouseWriteScope
        or AdministrationReadScope or AdministrationWriteScope;

    internal static bool IsAdministrationScope(string scope) => scope is AdministrationReadScope or AdministrationWriteScope;

    internal static void AddProofAuthentication(this IServiceCollection services, ManagedAuthenticationKeys? managedKeys = null,
        bool enableProofClient = true, IReadOnlyDictionary<string, ManagedClientRegistration>? managedClients = null,
        bool enableTenantProof = false, bool enableWarehouseCutover = false)
    {
        managedKeys?.RegisterDataProtection(services);
        if (!enableProofClient)
        {
            services.AddScoped<ManagedClientRegistry>(provider => new(
                provider.GetRequiredService<AuthDbContext>(), provider.GetRequiredService<IOpenIddictApplicationManager>(),
                managedClients ?? new Dictionary<string, ManagedClientRegistration>(StringComparer.Ordinal)));
            services.AddScoped<IManagedClientRegistry>(provider => provider.GetRequiredService<ManagedClientRegistry>());
            services.AddScoped<ManagedClientReconciler>();
        }
        const string requestAuthentication = "ProofRequestAuthentication";
        services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = requestAuthentication;
                options.DefaultChallengeScheme = requestAuthentication;
                options.DefaultForbidScheme = requestAuthentication;
            })
            .AddPolicyScheme(requestAuthentication, null, options => options.ForwardDefaultSelector = context =>
                ApiHttpBoundary.AppliesTo(context)
                    ? ApiBearerAuthenticationHandler.SchemeName
                    : CookieAuthenticationDefaults.AuthenticationScheme)
            .AddScheme<AuthenticationSchemeOptions, ApiBearerAuthenticationHandler>(
                ApiBearerAuthenticationHandler.SchemeName, options =>
                {
                    options.ForwardChallenge = ApiBearerAuthenticationHandler.BearerScheme;
                    options.ForwardForbid = ApiBearerAuthenticationHandler.BearerScheme;
                });

        services.AddDbContext<AuthDbContext>((provider, options) =>
        {
            var connection = provider.GetRequiredService<IConfiguration>()["ConnectionStrings:Default:ConnectionString"];
            options.UseSqlServer(connection, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AuthDbContext.Schema));
            options.UseOpenIddict();
        });
        services.AddScoped<IApiPrincipalAdapter, ApiPrincipalAdapter>();
        services.AddScoped<AccountSignInGate>();
        services.AddScoped<AccountSecurityStore>();
        services.AddSingleton(provider => new TenantProof(provider.GetRequiredService<IDataProtectionProvider>(),
            enableTenantProof, enableWarehouseCutover));
        services.AddScoped<TenantAuthority>();
        services.AddScoped(provider => provider.GetRequiredService<IHttpContextAccessor>().HttpContext?.Features.Get<ITenantContext>()
            ?? throw new InvalidOperationException("A validated tenant context is required."));
        services.AddScoped<IAccountTokenRevoker, AccountTokenRevoker>();
        services.AddScoped<AccountTokenCleanup>();
        services.AddScoped<SessionService>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<TokenFamilyLifecycle>();
        services.AddScoped<TokenFamilyCleanup>();
        services.AddHostedService<TokenFamilyCleanupWorker>();
        services.AddSingleton<LoginSourceThrottle>();
        services.AddHttpContextAccessor();
        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<TimeProvider>((options, clock) =>
            {
                options.TimeProvider = clock;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Events.OnCheckSlidingExpiration = async context =>
                {
                    if (!context.ShouldRenew)
                        return;

                    var gate = context.HttpContext.RequestServices.GetRequiredService<AccountSignInGate>();
                    context.ShouldRenew = await gate.ResolveCookieAsync(
                        context.Principal,
                        context.HttpContext.RequestAborted) is not null;
                };
            });
        services.Configure<AntiforgeryOptions>(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);
        services.AddCors(options =>
        {
            var browserOrigin = enableProofClient ? WebProbeOrigin : null;
            if (browserOrigin is null)
            {
                options.AddPolicy(TokenCorsPolicy, _ => { });
                options.AddPolicy(WebProbeCorsPolicy, _ => { });
                options.AddPolicy(SessionCorsPolicy, _ => { });
                return;
            }

            options.AddPolicy(TokenCorsPolicy, policy => policy
                .WithOrigins(browserOrigin).WithMethods(HttpMethods.Post)
                .WithHeaders(HeaderNames.Authorization, HeaderNames.ContentType));
            string[] apiHeaders = enableTenantProof
                ? [HeaderNames.Authorization, HeaderNames.ContentType, TenantProof.TenantHeader]
                : [HeaderNames.Authorization, HeaderNames.ContentType];
            if (enableTenantProof)
                options.AddPolicy(TenantReadCorsPolicy, policy => policy
                    .WithOrigins(browserOrigin).WithMethods(HttpMethods.Get)
                    .WithHeaders(apiHeaders)
                    .WithExposedHeaders(HeaderNames.WWWAuthenticate, HeaderNames.RetryAfter));

            options.AddPolicy(WebProbeCorsPolicy, policy => policy
                .WithOrigins(browserOrigin).WithMethods(HttpMethods.Post)
                .WithHeaders(apiHeaders)
                .WithExposedHeaders(HeaderNames.WWWAuthenticate, HeaderNames.RetryAfter));
            options.AddPolicy(SessionCorsPolicy, policy => policy
                .WithOrigins(browserOrigin).WithMethods(HttpMethods.Get, HttpMethods.Post)
                .WithHeaders(apiHeaders)
                .WithExposedHeaders(HeaderNames.WWWAuthenticate, HeaderNames.RetryAfter));
        });

        services.AddOpenIddict()
            .AddCore(options =>
            {
                options.DisableEntityCaching();
                options.UseEntityFrameworkCore().UseDbContext<AuthDbContext>();
            })
            .AddServer(options =>
            {
                options.SetAuthorizationEndpointUris("connect/authorize")
                    .SetTokenEndpointUris("connect/token")
                    .AllowAuthorizationCodeFlow()
                    .AllowRefreshTokenFlow()
                    .RequireProofKeyForCodeExchange()
                    .SetAccessTokenLifetime(TokenFamily.AccessLifetime)
                    .SetRefreshTokenLifetime(TokenFamily.IdleLifetime);
                if (managedKeys is null)
                    options.AddDevelopmentSigningCertificate().AddDevelopmentEncryptionCertificate();
                else
                    managedKeys.RegisterTokenCredentials(options);
                if (!enableProofClient)
                {
                    options.AddEventHandler<OpenIddictServerEvents.ValidateAuthorizationRequestContext>(handler => handler
                        .SetOrder(OpenIddictServerHandlers.Authentication.ValidateClientIdParameter.Descriptor.Order + 500)
                        .UseInlineHandler(ManagedClientGuard.ValidateAuthorizationAsync));
                    options.AddEventHandler<OpenIddictServerEvents.ValidateTokenRequestContext>(handler => handler
                        .SetOrder(OpenIddictServerHandlers.Exchange.ValidateClientIdParameter.Descriptor.Order + 500)
                        .UseInlineHandler(ManagedClientGuard.ValidateTokenRequestAsync));
                }
                options.Configure(server =>
                {
                    server.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain);
                    server.PromptValues.Remove(PromptValues.SelectAccount);
                    server.RefreshTokenReuseLeeway = null;
                    server.TokenValidationParameters.ClockSkew = TimeSpan.Zero;
                });
                options.AddEventHandler<OpenIddictServerEvents.ValidateTokenContext>(handler => handler
                    .UseScopedHandler<TokenFamilyLifecycle>()
                    .SetOrder(OpenIddictServerHandlers.Protection.ValidateTokenEntry.Descriptor.Order - 500));
                options.AddEventHandler<OpenIddictServerEvents.ProcessSignInContext>(handler => handler
                    .UseScopedHandler<TokenFamilyLifecycle>()
                    .SetOrder(OpenIddictServerHandlers.RedeemTokenEntry.Descriptor.Order - 500));
                options.AddEventHandler<OpenIddictServerEvents.ProcessSignInContext>(handler => handler
                    .UseScopedHandler<CapFamilyTokenExpirations>()
                    .SetOrder(OpenIddictServerHandlers.GenerateAccessToken.Descriptor.Order - 500));
                options.AddEventHandler<OpenIddictServerEvents.ProcessSignInContext>(handler => handler
                    .UseScopedHandler<CommitFamilyIssuance>()
                    .SetOrder(OpenIddictServerHandlers.AttachSignInParameters.Descriptor.Order - 500));
                options.AddEventHandler<OpenIddictServerEvents.ProcessErrorContext>(handler => handler
                    .UseScopedHandler<TokenFamilyLifecycle>()
                    .SetOrder(int.MinValue + 50_000));
                options.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough();
            })
            .AddValidation(options =>
            {
                options.UseLocalServer();
                options.AddAudiences(WarehouseAudience);
                if (enableTenantProof)
                    options.AddAudiences(TenantProof.Audience);
                options.EnableTokenEntryValidation();
                options.EnableAuthorizationEntryValidation();
                options.Configure(validation => validation.TokenValidationParameters.ClockSkew = TimeSpan.Zero);
                options.UseAspNetCore()
                    .DisableAccessTokenExtractionFromBodyForm()
                    .DisableAccessTokenExtractionFromQueryString();
                options.AddEventHandler<OpenIddictValidationEvents.ProcessAuthenticationContext>(handler => handler
                    .UseScopedHandler<ResolveBearerPrincipal>()
                    .SetOrder(OpenIddictValidationHandlers.ValidateAccessToken.Descriptor.Order + 1_000));
            });

        services.AddAuthorizationBuilder().AddPolicy(TenantProof.Policy, policy => policy
                .AddAuthenticationSchemes(ApiBearerAuthenticationHandler.SchemeName)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => context.User.HasScope(TenantProof.Scope)))
            .AddPolicy("AdministrationRead", policy => policy
                .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => context.User.HasScope(AdministrationReadScope)))
            .AddPolicy("AdministrationWrite", policy => policy
                .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => context.User.HasScope(AdministrationReadScope) &&
                    context.User.HasScope(AdministrationWriteScope)))
            .AddPolicy(WarehouseEndpoint.ReadPolicy, policy => policy
            .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.User.HasScope(WarehouseScope)))
            .AddPolicy(WarehouseEndpoint.WritePolicy, policy => policy
                .AddAuthenticationSchemes(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => context.User.HasScope(WarehouseWriteScope)));
    }
}
