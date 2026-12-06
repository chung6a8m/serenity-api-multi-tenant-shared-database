using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.Authentication;

public static class AuthenticationMigration
{
    public static async Task ApplyAsync(IServiceProvider services, CancellationToken cancellationToken = default,
        bool seedProofClients = true)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await database.Database.MigrateAsync(cancellationToken);

        var scopes = scope.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>();
        (string Name, string DisplayName)[] apiScopes =
        [
            (ProofAuthentication.WarehouseScope, "Read warehouse data"),
            (ProofAuthentication.WarehouseWriteScope, "Create, update or delete warehouse data"),
            (ProofAuthentication.AdministrationReadScope, "Read administrative data"),
            (ProofAuthentication.AdministrationWriteScope, "Write administrative data")
        ];
        foreach (var apiScope in apiScopes)
        {
            if (await scopes.FindByNameAsync(apiScope.Name, cancellationToken) is not null)
                continue;
            await scopes.CreateAsync(new OpenIddictScopeDescriptor
            {
                Name = apiScope.Name,
                DisplayName = apiScope.DisplayName,
                Resources = { ProofAuthentication.WarehouseAudience }
            }, cancellationToken);
        }

        if (!seedProofClients)
            return;
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        if (scope.ServiceProvider.GetRequiredService<TenantProof>().Enabled)
        {
            if (await scopes.FindByNameAsync(TenantProof.Scope, cancellationToken) is null)
            {
                await scopes.CreateAsync(new OpenIddictScopeDescriptor
                {
                    Name = TenantProof.Scope,
                    DisplayName = "Read authenticated tenant context",
                    Resources = { TenantProof.Audience }
                }, cancellationToken);
            }
            (string Id, string Redirect, string Type)[] tenantClients =
            [
                (TenantProof.ClientId, ProofAuthentication.RedirectUri, ApplicationTypes.Web),
                (TenantProof.WebClientId, ProofAuthentication.WebProbeRedirectUri, ApplicationTypes.Web),
                (TenantProof.NativeClientId, ProofAuthentication.DotNetProbeRedirectUri, ApplicationTypes.Native)
            ];
            foreach (var tenantClient in tenantClients)
            {
                if (await applications.FindByClientIdAsync(tenantClient.Id, cancellationToken) is not null)
                    continue;
                await applications.CreateAsync(new OpenIddictApplicationDescriptor
                {
                    ApplicationType = tenantClient.Type,
                    ClientId = tenantClient.Id,
                    ClientType = ClientTypes.Public,
                    DisplayName = tenantClient.Id,
                    RedirectUris = { new Uri(tenantClient.Redirect) },
                    Permissions =
                    {
                        Permissions.Endpoints.Authorization, Permissions.Endpoints.Token,
                        Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken,
                        Permissions.ResponseTypes.Code, Permissions.Prefixes.Scope + TenantProof.Scope
                    },
                    Requirements = { Requirements.Features.ProofKeyForCodeExchange }
                }, cancellationToken);
            }
        }

        (string ClientId, string DisplayName, string RedirectUri, string ApplicationType)[] clients =
        [
            (ProofAuthentication.ClientId, "SAPI proof client", ProofAuthentication.RedirectUri, ApplicationTypes.Web),
            (ProofAuthentication.WebProbeClientId, "SAPI web probe", ProofAuthentication.WebProbeRedirectUri, ApplicationTypes.Web),
            (ProofAuthentication.DotNetProbeClientId, "SAPI .NET probe", ProofAuthentication.DotNetProbeRedirectUri, ApplicationTypes.Native)
        ];

        var writePermission = Permissions.Prefixes.Scope + ProofAuthentication.WarehouseWriteScope;
        string[] adminPermissions =
        [
            Permissions.Prefixes.Scope + ProofAuthentication.AdministrationReadScope,
            Permissions.Prefixes.Scope + ProofAuthentication.AdministrationWriteScope
        ];
        foreach (var client in clients)
        {
            var supportsRefresh = client.ClientId is ProofAuthentication.WebProbeClientId or ProofAuthentication.DotNetProbeClientId;
            var existing = await applications.FindByClientIdAsync(client.ClientId, cancellationToken);
            if (existing is not null)
            {
                var addRefresh = supportsRefresh &&
                    !await applications.HasPermissionAsync(existing, Permissions.GrantTypes.RefreshToken, cancellationToken);
                var addWrite = !await applications.HasPermissionAsync(existing, writePermission, cancellationToken);
                var addAdministration = client.ClientId == ProofAuthentication.ClientId &&
                    !adminPermissions.All((await applications.GetPermissionsAsync(existing, cancellationToken)).Contains);
                if (addRefresh || addWrite || addAdministration)
                {
                    var update = new OpenIddictApplicationDescriptor();
                    await applications.PopulateAsync(update, existing, cancellationToken);
                    if (addRefresh)
                        update.Permissions.Add(Permissions.GrantTypes.RefreshToken);
                    if (addWrite)
                        update.Permissions.Add(writePermission);
                    if (addAdministration)
                        update.Permissions.UnionWith(adminPermissions);
                    await applications.UpdateAsync(existing, update, cancellationToken);
                }
                continue;
            }

            var descriptor = new OpenIddictApplicationDescriptor
            {
                ApplicationType = client.ApplicationType,
                ClientId = client.ClientId,
                ClientType = ClientTypes.Public,
                DisplayName = client.DisplayName,
                RedirectUris = { new Uri(client.RedirectUri) },
                Permissions =
                {
                    Permissions.Endpoints.Authorization,
                    Permissions.Endpoints.Token,
                    Permissions.GrantTypes.AuthorizationCode,
                    Permissions.ResponseTypes.Code,
                    Permissions.Prefixes.Scope + ProofAuthentication.WarehouseScope,
                    writePermission
                },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange }
            };
            if (supportsRefresh)
                descriptor.Permissions.Add(Permissions.GrantTypes.RefreshToken);
            if (client.ClientId == ProofAuthentication.ClientId)
                descriptor.Permissions.UnionWith(adminPermissions);
            await applications.CreateAsync(descriptor, cancellationToken);
        }
    }
}
