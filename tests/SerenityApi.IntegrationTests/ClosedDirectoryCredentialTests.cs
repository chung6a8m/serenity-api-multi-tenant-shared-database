using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Serenity.ComponentModel;
using Serenity.Abstractions;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public class ClosedDirectoryCredentialTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    [Fact]
    public async Task CachedDirectoryPasswordCannotAuthenticateThroughValidator()
    {
        var user = await AuthenticationProofTests.CreateUser(fixture, "directory-cache", allowRead: false);
        var cancellation = TestContext.Current.CancellationToken;
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(cancellation);
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.Users SET Source = 'ldap', LastDirectoryUpdate = SYSUTCDATETIME() WHERE UserId = @id";
        command.Parameters.AddWithValue("@id", user.Id);
        await command.ExecuteNonQueryAsync(cancellation);

        var validator = fixture.Host.Services.GetRequiredService<IUserPasswordValidator>();
        string? username = user.Username;
        Assert.True(validator.Validate(ref username, user.Password) != PasswordValidationResult.Valid,
            "A directory cache must not authenticate while directory sign-in is closed.");
    }
}
