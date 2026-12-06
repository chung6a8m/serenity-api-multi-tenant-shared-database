using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using SerenityApi.Authentication;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AccountSessionUpgradeTests(PreAccountSessionFixture fixture)
    : IClassFixture<PreAccountSessionFixture>
{
    [Fact]
    public async Task UpgradeQueuesUnboundFamiliesWithoutChangingEarlierRevocation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var unbound = Guid.NewGuid();
        var previouslyRevoked = Guid.NewGuid();
        var priorRevocation = DateTimeOffset.UnixEpoch;
        var now = DateTimeOffset.UtcNow;
        var browserId = Guid.NewGuid();
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO auth.TokenFamilies
                (Id, Subject, ClientId, AuthorizationId, CreatedAt, IdleExpiresAt, AbsoluteExpiresAt,
                 RefreshGeneration, RevokedAt, CleanupCompletedAt, CleanupAttempts, BrowserLoginId)
            VALUES
                ({unbound}, '1', 'legacy', 'legacy-grant-one', {now}, {now.AddDays(7)}, {now.AddDays(30)},
                 0, NULL, NULL, 0, {browserId}),
                ({previouslyRevoked}, '1', 'legacy', 'legacy-grant-two', {now}, {now.AddDays(7)}, {now.AddDays(30)},
                 0, {priorRevocation}, {priorRevocation}, 1, {browserId});
            """, cancellationToken);

        await AuthenticationMigration.ApplyAsync(fixture.Host.Services, cancellationToken);
        var families = await database.TokenFamilies.AsNoTracking().ToArrayAsync(cancellationToken);
        var queued = Assert.Single(families, family => family.Id == unbound);
        Assert.Null(queued.SecurityRevision);
        Assert.NotNull(queued.RevokedAt);
        Assert.Null(queued.CleanupCompletedAt);

        var earlier = Assert.Single(families, family => family.Id == previouslyRevoked);
        Assert.Equal(priorRevocation, earlier.RevokedAt);
        Assert.Equal(priorRevocation, earlier.CleanupCompletedAt);
        Assert.Empty(await database.BrowserLoginSessions.ToArrayAsync(cancellationToken));
    }
}

public sealed class PreAccountSessionFixture : ApiFixture
{
    protected override bool EnableAuthentication => true;

    protected override async Task ApplyAuthenticationMigrationsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await database.Database.GetService<IMigrator>().MigrateAsync("20261204130126_BrowserLoginFamilyBinding",
            cancellationToken);
    }
}
