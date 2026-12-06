using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using SerenityApi.AppServices;
using SerenityApi.Initialization;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationVersionTests(AdministrationPreVersionFixture fixture)
    : IClassFixture<AdministrationPreVersionFixture>
{
    [Fact]
    public async Task VersionBackfillAndExistingWritersUseSeparateVersions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var user = await CreateUser(fixture, "version-fixture", allowRead: false);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        int roleId = 0;
        roleId = Convert.ToInt32(await ScalarAsync("""
            INSERT dbo.Roles (RoleName) VALUES ('Existing version role');
            SELECT SCOPE_IDENTITY();
            """));
        BootstrapMigrations.Apply(fixture.Host.Services);
        var before = Assert.IsType<Guid>(await ScalarAsync("SELECT Version FROM dbo.Users WHERE UserId = @id;"));
        var roleBefore = Assert.IsType<Guid>(await ScalarAsync("SELECT Version FROM dbo.Roles WHERE RoleId = @role;"));
        Assert.NotEqual(Guid.Empty, before);
        Assert.NotEqual(Guid.Empty, roleBefore);

        var credentials = fixture.Host.Services.GetRequiredService<UserCredentials>();
        var observed = credentials.FindByUsername(user.Username.ToUpperInvariant())!;
        Assert.True(credentials.TryRehashPassword(observed, user.Password));
        var rehashed = Assert.IsType<Guid>(await ScalarAsync("SELECT Version FROM dbo.Users WHERE UserId = @id;"));
        Assert.NotEqual(before, rehashed);
        Assert.Equal(observed.SecurityRevision, credentials.FindByUsername(user.Username.ToUpperInvariant())!.SecurityRevision);

        await ScalarAsync("INSERT dbo.UserRoles (UserId, RoleId) VALUES (@id, @role);");
        Assert.NotEqual(rehashed, await ScalarAsync("SELECT Version FROM dbo.Users WHERE UserId = @id;"));
        await ScalarAsync("INSERT dbo.RolePermissions (RoleId, PermissionKey) VALUES (@role, 'Warehouse:Read');");
        Assert.NotEqual(roleBefore, await ScalarAsync("SELECT Version FROM dbo.Roles WHERE RoleId = @role;"));

        async Task<object?> ScalarAsync(string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("@id", user.Id);
            command.Parameters.AddWithValue("@role", roleId);
            return await command.ExecuteScalarAsync(cancellationToken);
        }
    }
}

public sealed class AdministrationPreVersionFixture : AuthenticationFixture
{
    protected override long? BusinessMigrationVersion => 20261205100000;
}
