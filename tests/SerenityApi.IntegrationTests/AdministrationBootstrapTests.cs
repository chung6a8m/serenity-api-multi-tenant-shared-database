using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using SerenityApi.Administration;
using SerenityApi.AppServices;
using System.Security.Cryptography;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationBootstrapTests(AdministrationBootstrapFixture fixture) : IClassFixture<AdministrationBootstrapFixture>
{
    [Fact]
    public async Task FreshManagedDatabaseCanBootstrapOfflineWithoutResettingInitializedRoot()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var provision = scope.ServiceProvider.GetRequiredService<AdministrationBootstrap>();
        var credentials = scope.ServiceProvider.GetRequiredService<UserCredentials>();
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

        Assert.False(await provision.IsReadyAsync(cancellationToken));
        Assert.True(provision.Apply(() => password));
        Assert.True(await provision.IsReadyAsync(cancellationToken));
        var before = Assert.IsType<UserRow>(credentials.FindByUsername("ADMIN"));
        Assert.NotEqual(Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed,
            UserCredentials.VerifyPassword(before, password));

        Assert.False(provision.Apply(() => throw new InvalidOperationException("The credential should not be requested again.")));
        var after = Assert.IsType<UserRow>(credentials.FindByUsername("ADMIN"));
        Assert.Equal(before.SecurityRevision, after.SecurityRevision);
        Assert.True(before.PasswordHash == after.PasswordHash);
    }
}

public sealed class AdministrationBootstrapFixture : AuthenticationFixture
{
    protected override void ConfigureHost(IWebHostBuilder builder) =>
        builder.UseSetting("PermissionService:SuperAdmins", "admin");
}
