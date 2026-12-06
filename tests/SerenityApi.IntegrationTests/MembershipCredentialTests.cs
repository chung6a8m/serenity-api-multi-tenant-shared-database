using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using SerenityApi.Administration;
using SerenityApi.AppServices;
using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class MembershipCredentialTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    [Fact]
    public async Task SignedInUserMustSupplyCsrfAndCurrentPasswordToChangePassword()
    {
        var user = await AuthenticationProofTests.CreateUser(fixture, "self-change", allowRead: false);
        var replacement = NewPassword();
        using var client = fixture.CreateClient();
        using var signIn = await LoginAsync(client, user.Username, user.Password);
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        using var form = await client.GetAsync("/Account/ChangePassword", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, form.StatusCode);
        var csrf = await ReadAntiforgeryAsync(form);

        using var missingCsrf = await PostChangeAsync(client, null, user.Password, replacement);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        using var wrongPassword = await PostChangeAsync(client, csrf, NewPassword(), replacement);
        Assert.Equal(HttpStatusCode.BadRequest, wrongPassword.StatusCode);
        using var originalClient = fixture.CreateClient();
        using var original = await LoginAsync(originalClient, user.Username, user.Password);
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);

        using var changed = await PostChangeAsync(client, csrf, user.Password, replacement);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var stored = await ReadCredentialAsync(user.Id);
        Assert.True(IsModernHash(stored.Hash));
        Assert.Empty(stored.Salt);
        using var oldPasswordClient = fixture.CreateClient();
        using var rejected = await LoginAsync(oldPasswordClient, user.Username, user.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        using var newPasswordClient = fixture.CreateClient();
        using var accepted = await LoginAsync(newPasswordClient, user.Username, replacement);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task LegacyLoginMigratesOnlyAfterSuccessfulVerificationAndModernHashRemainsCaseSensitive()
    {
        var user = await AuthenticationProofTests.CreateUser(fixture, "legacy-upgrade", allowRead: false);
        var original = await ReadCredentialAsync(user.Id);
        Assert.Equal(86, original.Hash.Length);

        using var client = fixture.CreateClient();
        using var wrong = await LoginAsync(client, user.Username, NewPassword());
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.True(original == await ReadCredentialAsync(user.Id), "Wrong password modified the credential.");

        using var first = await LoginAsync(client, user.Username, user.Password);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var upgraded = await ReadCredentialAsync(user.Id);
        Assert.True(IsModernHash(upgraded.Hash));
        Assert.True(upgraded.Hash.Length > original.Hash.Length);
        Assert.Empty(upgraded.Salt);

        using var second = await LoginAsync(client, user.Username, user.Password);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.True(upgraded == await ReadCredentialAsync(user.Id), "Modern hash was unexpectedly rewritten.");

        var alteredHash = ToggleLastLetterCase(upgraded.Hash);
        await StoreHashAsync(user.Id, alteredHash);
        using var altered = await LoginAsync(client, user.Username, user.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, altered.StatusCode);
        Assert.True(string.Equals(alteredHash, (await ReadCredentialAsync(user.Id)).Hash, StringComparison.Ordinal),
            "Verification rewrote a case-altered hash.");
    }

    [Fact]
    public async Task TrustedResetStoresModernCredentialForExistingUser()
    {
        var user = await AuthenticationProofTests.CreateUser(fixture, "trusted-reset", allowRead: false);
        var credentials = fixture.Host.Services.GetRequiredService<UserCredentials>();

        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        using (var schema = connection.CreateCommand())
        {
            schema.CommandText = "SELECT COL_LENGTH('dbo.Users', 'PasswordHash')";
            var bytes = Assert.IsType<short>(await schema.ExecuteScalarAsync(TestContext.Current.CancellationToken));
            Assert.Equal(UserRow.Fields.PasswordHash.Size * sizeof(char), (int)bytes);
        }

        using var client = fixture.CreateClient();
        using var original = await LoginAsync(client, user.Username, user.Password);
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);
        var beforeReset = await ReadCredentialAsync(user.Id);

        var replacement = NewPassword();
        Assert.True(credentials.SetPassword(user.Id, replacement));
        var afterReset = await ReadCredentialAsync(user.Id);
        Assert.True(IsModernHash(afterReset.Hash));
        Assert.Empty(afterReset.Salt);
        Assert.True(beforeReset != afterReset, "Reset did not update the stored credential.");

        using var previous = await LoginAsync(client, user.Username, user.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, previous.StatusCode);
        using var reset = await LoginAsync(client, user.Username, replacement);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
    }

    [Fact]
    public async Task RehashFromPreviouslyReadSqlCredentialCannotOverwriteCommittedReset()
    {
        var user = await AuthenticationProofTests.CreateUser(fixture, "rehash-race", allowRead: false);
        var credentials = fixture.Host.Services.GetRequiredService<UserCredentials>();
        var observed = credentials.FindByUsername(user.Username.ToUpperInvariant());
        Assert.NotNull(observed);
        var replacement = NewPassword();
        var allowRehash = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var rehash = RehashAfterResetAsync();
        try
        {
            Assert.True(credentials.SetPassword(user.Id, replacement));
        }
        finally
        {
            allowRehash.SetResult();
        }

        Assert.False(await rehash);
        using var client = fixture.CreateClient();
        using var oldPassword = await LoginAsync(client, user.Username, user.Password);
        Assert.Equal(HttpStatusCode.Unauthorized, oldPassword.StatusCode);
        using var newPassword = await LoginAsync(client, user.Username, replacement);
        Assert.Equal(HttpStatusCode.OK, newPassword.StatusCode);

        async Task<bool> RehashAfterResetAsync()
        {
            await allowRehash.Task.WaitAsync(TestContext.Current.CancellationToken);
            return credentials.TryRehashPassword(observed, user.Password);
        }
    }

    [Fact]
    public async Task RehashRejectsAStaleSnapshotWhenOnlyTheHashCasingChanged()
    {
        var user = await AuthenticationProofTests.CreateUser(fixture, "rehash-case", allowRead: false);
        var credentials = fixture.Host.Services.GetRequiredService<UserCredentials>();
        var observed = credentials.FindByUsername(user.Username.ToUpperInvariant());
        Assert.NotNull(observed);
        var alteredHash = ToggleLastLetterCase(observed.PasswordHash!);
        Assert.True(string.Equals(observed.PasswordHash, alteredHash, StringComparison.OrdinalIgnoreCase),
            "The two hashes must differ only in casing.");
        await StoreHashAsync(user.Id, alteredHash);

        Assert.False(credentials.TryRehashPassword(observed, user.Password));
        Assert.True(string.Equals(alteredHash, (await ReadCredentialAsync(user.Id)).Hash, StringComparison.Ordinal),
            "The stale snapshot overwrote the case-altered hash.");

        using var client = fixture.CreateClient();
        using var accepted = await LoginAsync(client, user.Username, user.Password);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.True(IsModernHash((await ReadCredentialAsync(user.Id)).Hash));
    }

    private async Task<(string Hash, string Salt)> ReadCredentialAsync(int id)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT PasswordHash, PasswordSalt FROM dbo.Users WHERE UserId = @id";
        command.Parameters.AddWithValue("@id", id);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        Assert.True(await reader.ReadAsync(TestContext.Current.CancellationToken));
        return (reader.GetString(0), reader.GetString(1));
    }

    private async Task StoreHashAsync(int id, string hash)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE dbo.Users SET PasswordHash = @hash WHERE UserId = @id";
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@hash", hash);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
    }

    private static string ToggleLastLetterCase(string hash)
    {
        var index = hash.LastIndexOfAny("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz".ToCharArray());
        Assert.True(index > 30, "Expected a letter within the digest.");
        var ch = hash[index];
        var changed = char.IsUpper(ch) ? char.ToLowerInvariant(ch) : char.ToUpperInvariant(ch);
        return string.Concat(hash.AsSpan(0, index), changed.ToString(), hash.AsSpan(index + 1));
    }

    private static Task<HttpResponseMessage> PostChangeAsync(HttpClient client, string? token,
        string currentPassword, string newPassword)
    {
        var fields = new Dictionary<string, string>
        {
            ["CurrentPassword"] = currentPassword,
            ["NewPassword"] = newPassword,
            ["ConfirmPassword"] = newPassword
        };
        if (token is not null)
            fields["__RequestVerificationToken"] = token;

        return PostAsync(client, "/Account/ChangePassword", fields);
    }

    private static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string username, string password)
    {
        using var form = await client.GetAsync("/Account/Login", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, form.StatusCode);
        return await PostAsync(client, "/Account/Login", new Dictionary<string, string>
        {
            ["Username"] = username,
            ["Password"] = password,
            ["__RequestVerificationToken"] = await ReadAntiforgeryAsync(form)
        });
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path,
        Dictionary<string, string> fields)
    {
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync(path, content, TestContext.Current.CancellationToken);
    }

    private static async Task<string> ReadAntiforgeryAsync(HttpResponseMessage form)
    {
        var html = await form.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var match = Regex.Match(html, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"");
        Assert.True(match.Success);
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static bool IsModernHash(string hash) => hash.StartsWith("v1$", StringComparison.Ordinal);

    private static string NewPassword() => Guid.NewGuid().ToString("N");
}
