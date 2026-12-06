using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using SerenityApi.Authentication;
using Xunit;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class RefreshRegistrationUpgradeTests(PreRefreshRegistrationFixture fixture)
    : IClassFixture<PreRefreshRegistrationFixture>
{
    [Fact]
    public async Task ExistingProofRegistrationsGainOnlyApplicableRefreshAndWarehouseWritePermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var before = await ReadRegistrations(cancellationToken);
        var writePermission = Permissions.Prefixes.Scope + ProofAuthentication.WarehouseWriteScope;
        Assert.All(before, registration =>
        {
            Assert.DoesNotContain(Permissions.GrantTypes.RefreshToken, registration.Permissions);
            Assert.DoesNotContain(writePermission, registration.Permissions);
        });

        await fixture.UpgradeAsync(cancellationToken);
        var after = await ReadRegistrations(cancellationToken);

        foreach (var original in before)
        {
            var upgraded = Assert.Single(after, candidate => candidate.ClientId == original.ClientId);
            Assert.Equal(original.EntryId, upgraded.EntryId);
            Assert.Equal(original.Redirect, upgraded.Redirect);
            Assert.Equal(original.ApplicationType, upgraded.ApplicationType);
            Assert.Equal(original.Requirements, upgraded.Requirements);
            var expectedPermissions = original.Permissions.Append(writePermission);
            if (original.ClientId is not ProofAuthentication.ClientId)
                expectedPermissions = expectedPermissions.Append(Permissions.GrantTypes.RefreshToken);
            if (original.ClientId == ProofAuthentication.ClientId)
                expectedPermissions = expectedPermissions.Concat([
                    Permissions.Prefixes.Scope + ProofAuthentication.AdministrationReadScope,
                    Permissions.Prefixes.Scope + ProofAuthentication.AdministrationWriteScope]);
            Assert.Equal(expectedPermissions.Order(StringComparer.Ordinal), upgraded.Permissions);
        }
    }

    private async Task<Registration[]> ReadRegistrations(CancellationToken cancellationToken)
    {
        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var registrations = new List<Registration>();
        foreach (var clientId in PreRefreshRegistrationFixture.ClientIds)
        {
            var entry = await applications.FindByClientIdAsync(clientId, cancellationToken);
            Assert.NotNull(entry);
            registrations.Add(new Registration(clientId, await applications.GetIdAsync(entry, cancellationToken),
                Assert.Single(await applications.GetRedirectUrisAsync(entry, cancellationToken)),
                await applications.GetApplicationTypeAsync(entry, cancellationToken),
                (await applications.GetPermissionsAsync(entry, cancellationToken)).Order(StringComparer.Ordinal).ToArray(),
                (await applications.GetRequirementsAsync(entry, cancellationToken)).Order(StringComparer.Ordinal).ToArray()));
        }

        return registrations.ToArray();
    }

    private sealed record Registration(string ClientId, string? EntryId, string Redirect, string? ApplicationType,
        string[] Permissions, string[] Requirements);
}

public sealed class PreRefreshRegistrationFixture : ApiFixture
{
    private static readonly (string Id, string Redirect, string Type)[] LegacyClients =
    [
        (ProofAuthentication.ClientId, ProofAuthentication.RedirectUri, ApplicationTypes.Web),
        (ProofAuthentication.WebProbeClientId, ProofAuthentication.WebProbeRedirectUri, ApplicationTypes.Web),
        (ProofAuthentication.DotNetProbeClientId, ProofAuthentication.DotNetProbeRedirectUri, ApplicationTypes.Native)
    ];

    private bool applyUpgrade;
    internal static IEnumerable<string> ClientIds => LegacyClients.Select(client => client.Id);
    protected override bool EnableAuthentication => true;

    internal Task UpgradeAsync(CancellationToken cancellationToken)
    {
        applyUpgrade = true;
        return RestartAsync(cancellationToken);
    }

    protected override async Task ApplyAuthenticationMigrationsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        if (applyUpgrade)
        {
            await base.ApplyAuthenticationMigrationsAsync(services, cancellationToken);
            return;
        }

        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await database.Database.GetService<IMigrator>().MigrateAsync("20261204101454_InitialOpenIddict", cancellationToken);
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        foreach (var client in LegacyClients)
        {
            await applications.CreateAsync(new OpenIddictApplicationDescriptor
            {
                ApplicationType = client.Type,
                ClientId = client.Id,
                ClientType = ClientTypes.Public,
                DisplayName = client.Id,
                RedirectUris = { new Uri(client.Redirect) },
                Permissions =
                {
                    Permissions.Endpoints.Authorization,
                    Permissions.Endpoints.Token,
                    Permissions.GrantTypes.AuthorizationCode,
                    Permissions.ResponseTypes.Code,
                    Permissions.Prefixes.Scope + ProofAuthentication.WarehouseScope
                },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange }
            }, cancellationToken);
        }
    }
}
