using Microsoft.AspNetCore.Authentication.Cookies;
using Serenity.Extensions.DependencyInjection;
using SerenityApi.Administration;
using SerenityApi.AppServices;
using SerenityApi.Authentication;
using SerenityApi.Warehouse;

namespace SerenityApi.Initialization;

internal static class BootstrapServices
{
    public static void AddBootstrapServices(this IServiceCollection services, IConfiguration configuration)
    {
        var mvc = services.AddControllersWithViews(options =>
        {
            options.Filters.Add<AutoValidateAntiforgeryTokenAttribute>();
            options.Conventions.Add(new ServiceEndpointActionConvention(configuration.GetValue<bool>(TenantProof.EnabledSetting),
                configuration.GetValue<bool>(TenantWarehouseCutover.Setting)));
        });
        // Only this application's controllers are eligible for routing.
        mvc.ConfigureApplicationPartManager(manager =>
        {
            var app = typeof(Program).Assembly;
            foreach (var part in manager.ApplicationParts.OfType<Microsoft.AspNetCore.Mvc.ApplicationParts.AssemblyPart>()
                .Where(part => part.Assembly != app).ToArray())
                manager.ApplicationParts.Remove(part);
        });
        services.AddApplicationPartsTypeSource(tryPartRecovery: false);
        services.AddServiceEndpointConventions();
        services.Configure<JsonOptions>(options => JSON.Defaults.Populate(options.JsonSerializerOptions));
        services.Configure<UserEntityOptions>(options => options.RowType = typeof(UserRow));
        services.Configure<ConnectionStringOptions>(configuration.GetSection("ConnectionStrings"));
        services.AddOptions<WarehouseRequestLimits>()
            .BindConfiguration("Warehouse")
            .Validate(limits => limits.MaxJsonBodyBytes is > 0 and <= 65536,
                "Warehouse:MaxJsonBodyBytes must be between 1 and 65536.")
            .ValidateOnStart();
        services.ConfigureSection<PermissionServiceOptions>(configuration);
        services.AddAntiforgery(options => options.HeaderName = "X-CSRF-TOKEN");
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = ".AspNetAuth";
                options.LoginPath = "/Account/Login";
                options.AccessDeniedPath = "/Account/AccessDenied";
                options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
                options.SlidingExpiration = true;
            });

        services.AddSingleton<IPermissionService, PermissionService>();
        services.AddSingleton<IPermissionKeyLister, PermissionKeyLister>();
        services.AddRoleListService<RoleListService>();
        services.AddSingleton<IRolePermissionService, RolePermissionService>();
        services.AddSingleton<UserCredentials>();
        services.AddSingleton<AdministrationBootstrap>();
        services.AddScoped(provider => new AdministrationRoleWriter(provider.GetRequiredService<AdministrationWriteGuard>(),
            provider.GetRequiredService<AdministrationUserWriter>(), provider.GetRequiredService<ITwoLevelCache>(),
            provider.GetRequiredService<ITypeSource>(), provider.GetRequiredService<AdminRoleReference>()));
        services.AddSingleton<AdminRoleReference>();
        services.AddScoped(provider => new AdministrationPermissionWriter(provider.GetRequiredService<AdministrationWriteGuard>(),
            provider.GetRequiredService<AdministrationUserWriter>(), provider.GetRequiredService<AdministrationRoleWriter>()));
        services.AddSingleton<TargetPermissionEvaluator>();
        services.AddSingleton<IUserGrantedPermissionsProvider, UserGrantedPermissionsProvider>();
        services.AddScoped<IPermissionGrantValidator, PermissionGrantValidator>();
        services.AddOptions<PermissionGrantOptions>().Configure(options =>
        {
            options.Grantable = "";
            options.HolderOnly = "*";
            options.SuperAdminOnly = "Administration:Security, Administration:Credentials";
            options.UseDefaultTiers = true;
        });
        services.AddScoped<AdministrationWriteGuard>();
        services.AddScoped<AdministrationReader>();
        services.AddScoped<AdminRoleLookupSource>();
        services.AddScoped<WarehouseLookupSource>();
        services.AddScoped(provider => new AdministrationUserWriter(provider.GetRequiredService<AdministrationWriteGuard>(),
            provider.GetRequiredService<UserCredentials>(), provider.GetRequiredService<IOptions<PermissionServiceOptions>>()));
        services.AddSingleton<UserPasswordValidator>();
        services.AddSingleton<IUserPasswordValidator>(provider => provider.GetRequiredService<UserPasswordValidator>());
        services.AddUserListService<UserListService>();
        services.AddUserProvider<UserAccessor, UserRetrieveService>();
        services.AddHttpContextAccessor();
        services.AddHttpContextItemsAccessor();
        services.AddLocalTextInitializer();
        services.AddSingleton<IImplicitBehaviorRegistry, BusinessImplicitBehaviorRegistry>();
        services.AddServiceHandlers();
    }

    // Serenity instantiates implicit behaviors before checking their row metadata.
    // This host leaves file processing and its storage dependencies disabled.
    private sealed class BusinessImplicitBehaviorRegistry(ITypeSource types)
        : DefaultImplicitBehaviorRegistry(types), IImplicitBehaviorRegistry
    {
        IEnumerable<Type> IImplicitBehaviorRegistry.GetTypes() =>
            GetTypes().Where(type => !typeof(FileUploadBehavior).IsAssignableFrom(type));
    }
}
