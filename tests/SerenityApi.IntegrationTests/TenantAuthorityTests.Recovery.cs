using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using System.Net;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed partial class TenantAuthorityTests
{
    [Fact(Explicit = true)]
    public async Task RestoredTenantSessionFamiliesRequireOfflineInvalidation()
    {
        await using var origin = new TenantProofFixture();
        await origin.InitializeAsync();
        var (a, b, aOnly, bOnly, _) = await Seed(origin);
        using var browserA = origin.CreateClient();
        using var browserB = origin.CreateClient();
        using var api = origin.CreateClient();
        var tokenA = await Issue(browserA, aOnly, a);
        var tokenB = await Issue(browserB, bOnly, b);
        await AssertContext(api, tokenA.Access, a, aOnly.Id);
        await AssertContext(api, tokenB.Access, b, bOnly.Id);

        await using var source = new SqlConnection(origin.ConnectionString);
        await source.OpenAsync(Cancellation);
        await WarehouseTenantPreparationTests.RehearseRestoreAsync(origin, source, async (_, original) =>
        {
            await Sql(original, "UPDATE dbo.TenantMemberships SET IsActive = 0 WHERE TenantId = @tenant AND UserId = @user;",
                new("@tenant", a), new("@user", aOnly.Id));
            await AssertDenied(api, tokenA.Access);
            await AssertContext(api, tokenB.Access, b, bOnly.Id);
        }, restoredVersion: null, restoredTenantColumn: true, verifyRestored: async restored =>
        {
            WebApplicationFactory<Program> RestoredHost() => origin.Host.WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default:ConnectionString"] = restored.ConnectionString
                })));

            // The isolated TestServer reproduces the snapshot only. It has no listening socket.
            await using (var isolated = RestoredHost())
            using (var oldApi = RecoveryClient(isolated))
            {
                await AssertContext(oldApi, tokenA.Access, a, aOnly.Id);
                await AssertContext(oldApi, tokenB.Access, b, bOnly.Id);
            }

            var target = restored.Database;
            var script = (await File.ReadAllTextAsync(System.IO.Path.Combine(AppContext.BaseDirectory, "Invalidate-RestoredSessions.sql"), Cancellation))
                .Replace("$(ExpectedDatabase)", target, StringComparison.Ordinal);
            var online = await Assert.ThrowsAsync<SqlException>(() => Sql(restored, script));
            Assert.Equal(51041, online.Number);
            await using var master = new SqlConnection(new SqlConnectionStringBuilder(restored.ConnectionString) { InitialCatalog = "master" }.ConnectionString);
            await master.OpenAsync(Cancellation);
            await restored.CloseAsync();
            await Sql(master, $"ALTER DATABASE [{target}] SET RESTRICTED_USER WITH ROLLBACK IMMEDIATE;");
            try
            {
                await restored.OpenAsync(Cancellation);
                await Sql(restored, script);
                using var count = restored.CreateCommand();
                count.CommandText = """
                    SELECT COUNT(*) FROM auth.TokenFamilies
                    WHERE RevokedAt IS NOT NULL AND TenantAuthorityVersion IS NOT NULL AND TenantId IN (@a, @b);
                    """;
                count.Parameters.AddRange(new SqlParameter[] { new("@a", a), new("@b", b) });
                Assert.Equal(2, await count.ExecuteScalarAsync(Cancellation));
            }
            finally
            {
                await restored.CloseAsync();
                await Sql(master, $"ALTER DATABASE [{target}] SET MULTI_USER;");
            }

            await using var recovered = RestoredHost();
            using var reopenedApi = RecoveryClient(recovered);
            await AssertDenied(reopenedApi, tokenA.Access);
            await AssertDenied(reopenedApi, tokenB.Access);
            await AssertRefreshRejected(reopenedApi, tokenA.Refresh, "invalid_grant");
            await AssertRefreshRejected(reopenedApi, tokenB.Refresh, "invalid_grant");
            using var freshBrowser = RecoveryClient(recovered);
            var newA = await Issue(freshBrowser, aOnly, a);
            await AssertContext(reopenedApi, newA.Access, a, aOnly.Id);
            await restored.OpenAsync(Cancellation);
            RecordReceipt("restored-tenant-families", "http-sql", new
            {
                OnlineGateSqlError = online.Number, RestoredPriorAccessStatus = 200, TenantFamiliesRevoked = 2,
                StaleAccessStatus = 401, StaleRefreshError = "invalid_grant", ReauthorizedStatus = 200
            });
        });
    }

    private static HttpClient RecoveryClient(WebApplicationFactory<Program> host) => host.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new("https://localhost"), AllowAutoRedirect = false });
}
