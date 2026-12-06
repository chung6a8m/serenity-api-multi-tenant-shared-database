using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using SerenityApi.Authentication;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class ManagedClientUpgradeTests(LegacyManagedRegistrationFixture fixture)
    : IClassFixture<LegacyManagedRegistrationFixture>
{
    [Fact]
    public async Task MigrationPreservesLegacyApplicationAndAdoptionRevokesItsUnboundFamily()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var legacy = ManagedClientRegistration.ReadManifest(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Authentication:Client:Id"] = "legacy-web",
                ["Authentication:Client:RedirectUri"] = "https://web.example.test/callback",
                ["Authentication:Client:EnableBrowserCors"] = "true"
            }).Build());
        var policy = legacy["legacy-web"];
        var familyId = Guid.NewGuid();
        string? applicationId;
        await using (var before = fixture.Host.Services.CreateAsyncScope())
        {
            var services = before.ServiceProvider;
            var database = services.GetRequiredService<AuthDbContext>();
            var applications = services.GetRequiredService<IOpenIddictApplicationManager>();
            var official = await applications.CreateAsync(policy.ToApplication(), cancellationToken);
            applicationId = await applications.GetIdAsync(official, cancellationToken);
            await database.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO auth.TokenFamilies
                  (Id, Subject, ClientId, AuthorizationId, CreatedAt, AbsoluteExpiresAt, IdleExpiresAt,
                   RefreshGeneration, CleanupAttempts, SecurityRevision)
                VALUES ({familyId}, '1', {policy.ClientId}, 'synthetic-legacy-grant', SYSUTCDATETIME(),
                        DATEADD(day, 1, SYSUTCDATETIME()), DATEADD(day, 1, SYSUTCDATETIME()), 0, 0, 1);
                """, cancellationToken);
            await database.Database.MigrateAsync(cancellationToken);
        }

        await using var after = fixture.Host.Services.CreateAsyncScope();
        var auth = after.ServiceProvider.GetRequiredService<AuthDbContext>();
        var manager = after.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        Assert.NotNull(await manager.FindByIdAsync(applicationId!, cancellationToken));
        Assert.Empty(await auth.ManagedClients.ToListAsync(cancellationToken));
        var old = await auth.TokenFamilies.AsNoTracking().SingleAsync(family => family.Id == familyId, cancellationToken);
        Assert.Null(old.ClientGeneration);
        Assert.Null(old.RevokedAt);

        var reconciler = new ManagedClientReconciler(auth, manager, TimeProvider.System);
        await reconciler.RunAsync(legacy, apply: true, adopt: policy.ClientId, cancellationToken);
        var row = await auth.ManagedClients.SingleAsync(cancellationToken);
        Assert.Equal(applicationId, row.ApplicationId);
        Assert.Equal(1L, row.Generation);
        var replaced = await auth.TokenFamilies.AsNoTracking().SingleAsync(family => family.Id == familyId, cancellationToken);
        Assert.Null(replaced.ClientGeneration);
        Assert.NotNull(replaced.RevokedAt);
        Assert.Null(replaced.CleanupCompletedAt);

        var plural = ManagedClientRegistration.ReadManifest(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Authentication:Clients:0:ClientId"] = "legacy-web",
                ["Authentication:Clients:0:Kind"] = "Web",
                ["Authentication:Clients:0:RedirectUris:0"] = "https://web.example.test/callback",
                ["Authentication:Clients:0:BrowserOrigins:0"] = "https://web.example.test",
                ["Authentication:Clients:0:AllowedScopes:0"] = "warehouse.write",
                ["Authentication:Clients:0:AllowedScopes:1"] = "warehouse.read",
                ["Authentication:Clients:0:AllowRefresh"] = "true"
            }).Build());
        Assert.Equal("Unchanged", Assert.Single(await reconciler.RunAsync(plural, apply: false, adopt: null, cancellationToken)).Action);
    }
}

public sealed class LegacyManagedRegistrationFixture : ApiFixture
{
    protected override bool EnableAuthentication => true;

    protected override async Task ApplyAuthenticationMigrationsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await database.Database.GetService<IMigrator>()
            .MigrateAsync("20261204135423_AccountSessionRevision", cancellationToken);
    }
}
