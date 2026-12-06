using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Serenity.Data;
using SerenityApi.AppServices;
using SerenityApi.Authentication;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AccountSecurityTransactionTests(ApiFixture fixture) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task PasswordResetAndAccountStatusChangesBothCommitRevocationWork()
    {
        var user = await AuthenticationProofTests.CreateUser(fixture, "account-commit", allowRead: false);
        var credentials = fixture.Host.Services.GetRequiredService<UserCredentials>();
        Assert.True(credentials.SetPassword(user.Id, NewPassword()));
        Assert.Equal(1L, await ReadRevisionAsync(user.Id));
        Assert.Equal(1, await ReadWorkCountAsync(user.Id));

        await ExecuteAsync("UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @id", user.Id);
        Assert.Equal(2L, await ReadRevisionAsync(user.Id));
        Assert.Equal(2, await ReadWorkCountAsync(user.Id));

        await ExecuteAsync("UPDATE dbo.Users SET IsActive = 1 WHERE UserId = @id", user.Id);
        Assert.Equal(3L, await ReadRevisionAsync(user.Id));
        Assert.Equal(3, await ReadWorkCountAsync(user.Id));

        await ExecuteAsync("DELETE FROM dbo.Users WHERE UserId = @id", user.Id);
        Assert.Null(await ReadRevisionAsync(user.Id));
        Assert.Equal(4, await ReadWorkCountAsync(user.Id));
    }

    [Theory]
    [InlineData("dbo.Users", "SecurityRevision = 0")]
    [InlineData("dbo.AccountTokenRevocations", "SecurityRevision = 0")]
    public async Task FailedRevisionOrOutboxWriteRollsBackCredentialAndStatus(string table, string allowed)
    {
        var user = await AuthenticationProofTests.CreateUser(fixture, "account-rollback", allowRead: false);
        var credentials = fixture.Host.Services.GetRequiredService<UserCredentials>();
        var original = credentials.FindByUsername(user.Username.ToUpperInvariant());
        Assert.NotNull(original);
        // The constraint only fails writes for this synthetic user and this database.
        await ExecuteAsync($"ALTER TABLE {table} ADD CONSTRAINT CK_AccountSecurityTest CHECK (UserId <> {user.Id} OR {allowed})",
            user.Id);
        try
        {
            var resetError = Assert.Throws<SqlException>(() => credentials.SetPassword(user.Id, NewPassword()));
            Assert.Equal(547, resetError.Number);
            var changeError = Assert.Throws<SqlException>(() => credentials.ChangePassword(user.Id, user.Password, NewPassword()));
            Assert.Equal(547, changeError.Number);
            var statusError = await Assert.ThrowsAsync<SqlException>(() =>
                ExecuteAsync("UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @id", user.Id));
            Assert.Equal(547, statusError.Number);

            Assert.True(credentials.IsCurrent(original), "A failed transaction changed the observed credential or state.");
            Assert.Equal(0L, await ReadRevisionAsync(user.Id));
            Assert.Equal(0, await ReadWorkCountAsync(user.Id));
        }
        finally
        {
            await ExecuteAsync($"ALTER TABLE {table} DROP CONSTRAINT CK_AccountSecurityTest", user.Id);
        }
    }

    [Fact]
    public async Task CredentialRehashKeepsRevisionAndDoesNotQueueRevocation()
    {
        var user = await AuthenticationProofTests.CreateUser(fixture, "account-rehash", allowRead: false);
        var credentials = fixture.Host.Services.GetRequiredService<UserCredentials>();
        var original = credentials.FindByUsername(user.Username.ToUpperInvariant());
        Assert.NotNull(original);

        Assert.True(credentials.TryRehashPassword(original, user.Password));

        Assert.False(credentials.IsCurrent(original));
        Assert.Equal(0L, await ReadRevisionAsync(user.Id));
        Assert.Equal(0, await ReadWorkCountAsync(user.Id));
    }

    [Fact]
    public async Task RevokeAllQueuesOneJobAndAcknowledgingItIsIdempotent()
    {
        var user = await AuthenticationProofTests.CreateUser(fixture, "account-job", allowRead: false);
        var connections = fixture.Host.Services.GetRequiredService<ISqlConnections>();
        var store = new AccountSecurityStore(connections);
        var cancellationToken = TestContext.Current.CancellationToken;

        Assert.Equal(1L, store.RevokeAll(user.Id, expectedRevision: 0));
        Assert.Null(store.RevokeAll(user.Id, expectedRevision: 0));
        Assert.Equal(1L, await store.GetActiveRevisionAsync(user.Id, cancellationToken));
        Assert.Equal(1, await ReadWorkCountAsync(user.Id));

        var work = Assert.Single(await store.GetPendingAsync(cancellationToken), work => work.UserId == user.Id);
        Assert.Equal(1L, work.SecurityRevision);
        Assert.True(await store.StartAttemptAsync(work, cancellationToken));
        await store.CompleteAsync(work, cancellationToken);
        await store.CompleteAsync(work, cancellationToken);
        Assert.False(await store.StartAttemptAsync(work, cancellationToken));
        Assert.DoesNotContain(await store.GetPendingAsync(cancellationToken), work => work.UserId == user.Id);
    }

    private async Task<long?> ReadRevisionAsync(int userId)
    {
        await using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT SecurityRevision FROM dbo.Users WHERE UserId = @id";
        command.Parameters.AddWithValue("@id", userId);
        return (long?)await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }

    private async Task<int> ReadWorkCountAsync(int userId)
    {
        await using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM dbo.AccountTokenRevocations WHERE UserId = @id";
        command.Parameters.AddWithValue("@id", userId);
        return (int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private async Task ExecuteAsync(string sql, int userId)
    {
        await using var connection = await OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", userId);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private async Task<SqlConnection> OpenAsync()
    {
        var connection = new SqlConnection(fixture.ConnectionString);
        try
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static string NewPassword() => $"Test!{Guid.NewGuid():N}";
}
