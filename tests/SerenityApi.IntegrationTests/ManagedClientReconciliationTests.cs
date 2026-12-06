using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using SerenityApi.Authentication;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class ManagedClientReconciliationTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    [Fact]
    public async Task ReconcileIsIdempotentAndAtomic()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = Web("managed-a");
        var second = Web("managed-b");
        await using (var setup = fixture.Host.Services.CreateAsyncScope())
        {
            var manager = setup.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            await manager.CreateAsync(second.ToApplication(), cancellationToken);
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => Reconcile([first, second], apply: true));
        await using (var checkScope = fixture.Host.Services.CreateAsyncScope())
        {
            var manager = checkScope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            Assert.Null(await manager.FindByClientIdAsync(first.ClientId, cancellationToken));
            var database = checkScope.ServiceProvider.GetRequiredService<AuthDbContext>();
            Assert.False(await database.ManagedClients.AnyAsync(row => row.ClientId == first.ClientId, cancellationToken));
            await manager.DeleteAsync((await manager.FindByClientIdAsync(second.ClientId, cancellationToken))!, cancellationToken);
        }

        Assert.Equal("Create", FirstChange(await Reconcile([first], apply: false)).Action);
        Assert.Equal("Create", FirstChange(await Reconcile([first], apply: true)).Action);
        Assert.Equal("Unchanged", FirstChange(await Reconcile([first], apply: true)).Action);
        Assert.Equal("DisplayName", FirstChange(await Reconcile([first with { DisplayName = "Renamed" }], apply: true)).Action);
        Assert.Equal(1L, FirstChange(await Reconcile([first with { DisplayName = "Renamed" }], apply: false)).Generation);
        Assert.Equal("SecurityUpdate", FirstChange(await Reconcile([first with { AllowRefresh = false }], apply: true)).Action);
        Assert.Equal("Remove", (await Reconcile([], apply: true)).Single(change => change.ClientId == first.ClientId).Action);
        Assert.Equal("Recreate", FirstChange(await Reconcile([first], apply: true)).Action);

        await using var scope = fixture.Host.Services.CreateAsyncScope();
        Assert.Equal(4L, (await scope.ServiceProvider.GetRequiredService<AuthDbContext>().ManagedClients
            .SingleAsync(row => row.ClientId == first.ClientId, cancellationToken)).Generation);

        ManagedClientChange FirstChange(IReadOnlyList<ManagedClientChange> changes) =>
            changes.Single(change => change.ClientId == first.ClientId);
    }

    [Fact]
    public async Task SingularUpgradeRequiresExplicitAdoption()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = Web("pre-existing");
        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await manager.CreateAsync(client.ToApplication(), cancellationToken);
        Assert.NotNull(application);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Reconcile([client], apply: true));
        var altered = client with { AllowRefresh = false };
        await Assert.ThrowsAsync<InvalidOperationException>(() => Reconcile([altered], apply: true, adopt: client.ClientId));
        Assert.Contains(await Reconcile([client], apply: true, adopt: client.ClientId), change => change.Action == "Adopt");
    }

    private async Task<IReadOnlyList<ManagedClientChange>> Reconcile(ManagedClientRegistration[] registrations, bool apply,
        string? adopt = null)
    {
        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var reconciler = new ManagedClientReconciler(services.GetRequiredService<AuthDbContext>(),
            services.GetRequiredService<IOpenIddictApplicationManager>(), TimeProvider.System);
        return await reconciler.RunAsync(registrations.ToDictionary(item => item.ClientId, StringComparer.Ordinal),
            apply, adopt, TestContext.Current.CancellationToken);
    }

    private static ManagedClientRegistration Web(string id) => new(id, id, false,
        ["https://client.example.test/callback"], ["warehouse.read", "warehouse.write"], true, [], true);
}
