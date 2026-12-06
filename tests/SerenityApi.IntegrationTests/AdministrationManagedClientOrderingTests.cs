using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using SerenityApi.Administration;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationManagedClientOrderingTests(ManagedAdministrationAuthenticationFixture fixture,
    ITestOutputHelper output) : IClassFixture<ManagedAdministrationAuthenticationFixture>
{
    private const string WritePath = "/api/v1/Administration/User/Update";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManagedClientDisableAndAdministrationWriteCommitInOrder(bool mutationFirst)
    {
        await fixture.ReconcileAsync(enabled: true, Cancellation);
        var actor = await CreateUser(fixture, "managed-delegated-admin", allowRead: false);
        var target = await CreateUser(fixture, "managed-edit-target", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using var command = sql.CreateCommand();
        command.Parameters.AddWithValue("@client", ManagedClientAuthenticationFixture.ClientId);
        command.Parameters.AddWithValue("@actor", actor.Id);
        command.Parameters.AddWithValue("@subject", actor.Id.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@target", target.Id);
        // The temp table must be created in session scope, outside a parameterized batch.
        using (var credentialSnapshot = sql.CreateCommand())
        {
            credentialSnapshot.CommandText = "SELECT TOP (0) PasswordHash, PasswordSalt INTO #ManagedOriginalCredential FROM dbo.Users;";
            await credentialSnapshot.ExecuteNonQueryAsync(Cancellation);
        }
        command.CommandText = """
            INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@actor, 'Administration:Security', 1);
            INSERT #ManagedOriginalCredential SELECT PasswordHash, PasswordSalt FROM dbo.Users WHERE UserId = @target;
            """;
        await command.ExecuteNonQueryAsync(Cancellation);

        var barrier = new ManagedClientLifecycleTests.ActionBarrier(WritePath, afterAction: mutationFirst);
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<MvcOptions>(options => options.Filters.Add(barrier))));
        using var api = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var authorization = AuthorizationRequest.Create(clientId: ManagedClientAuthenticationFixture.ClientId,
            redirectUri: ManagedClientAuthenticationFixture.Callback, scope: "administration.read administration.write");
        var code = await GrantCode(api, actor, authorization);
        using var issued = await ExchangeCode(api, code, authorization.Verifier, ManagedClientAuthenticationFixture.ClientId,
            ManagedClientAuthenticationFixture.Callback);
        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        using var tokens = await ReadJson(issued);
        api.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.RootElement.GetProperty("access_token").GetString());
        using var warmed = await api.GetAsync("/api/v1/me", Cancellation);
        Assert.Equal(HttpStatusCode.OK, warmed.StatusCode);
        using var capabilities = await ReadJson(warmed);
        Assert.Contains(capabilities.RootElement.GetProperty("Operations").EnumerateArray(),
            operation => operation.GetString() == "AdminUserUpdate");

        var before = await ReadState();
        Assert.True(before.Enabled);
        Assert.True(before.CredentialUnchanged);
        Assert.Equal(1, before.CurrentFamilies);
        Assert.Equal(0, before.RevokedFamilies);
        Assert.Equal(0, before.AuditCount);
        Receipt("before", before);

        var write = Update(before.Version, "Managed client ordering edit");
        Task? reconcile = null;
        try
        {
            var reached = await Task.WhenAny(barrier.Arrived.Task, write).WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
            if (reached == write)
            {
                using var early = await write;
                Assert.Fail($"User/Update returned {(int)early.StatusCode} before its barrier.");
            }

            if (mutationFirst)
            {
                reconcile = fixture.ReconcileAsync(enabled: false, Cancellation);
                await WaitForRegistryLock();
                Assert.False(reconcile.IsCompleted);
                Receipt("checkpoint", new { WriteHandlerReturned = true, RegistryWriterBlockedInSql = true });
            }
            else
            {
                await fixture.ReconcileAsync(enabled: false, Cancellation);
                var disabled = await ReadState();
                Receipt("checkpoint", new { WriteHandlerPending = true, RegistryDisableCommitted = !disabled.Enabled, State = disabled });
                Assert.Equal(before.Version, disabled.Version);
                Assert.Equal(before.Generation + 1, disabled.Generation);
                Assert.False(disabled.Enabled);
            }
        }
        finally
        {
            barrier.Release.TrySetResult();
        }

        using var response = await write;
        if (reconcile is not null)
            await reconcile;
        var after = await ReadState();
        using var payload = await ReadJson(response);
        var result = ErrorCode(payload);
        Receipt("after", new { Status = (int)response.StatusCode, Code = result, State = after });
        Assert.Equal(mutationFirst ? HttpStatusCode.OK : HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(mutationFirst ? null : "NotLoggedIn", result);
        if (!mutationFirst)
            AssertInvalidTokenChallenge(response);
        Assert.Equal(mutationFirst, after.Version != before.Version);
        Assert.Equal(mutationFirst ? "Managed client ordering edit" : before.DisplayName, after.DisplayName);
        Assert.Equal(before.SecurityRevision, after.SecurityRevision);
        Assert.Equal(before.PermissionGeneration, after.PermissionGeneration);
        Assert.True(after.CredentialUnchanged);
        Assert.True(after.ActorSecurityGrant);
        Assert.False(after.Enabled);
        Assert.Equal(before.Generation + 1, after.Generation);
        Assert.Equal(0, after.CurrentFamilies);
        Assert.Equal(1, after.RevokedFamilies);
        Assert.Equal(mutationFirst ? 1 : 0, after.AuditCount);
        Assert.Equal(mutationFirst ? "DisplayName" : null, after.AuditFields);

        using var subsequent = await Update(after.Version, "Must remain unchanged");
        using var denial = await ReadJson(subsequent);
        var subsequentCode = ErrorCode(denial);
        Receipt("subsequent", new { Status = (int)subsequent.StatusCode, Code = subsequentCode });
        Assert.Equal(HttpStatusCode.Unauthorized, subsequent.StatusCode);
        Assert.Equal("NotLoggedIn", subsequentCode);
        AssertInvalidTokenChallenge(subsequent);
        Assert.Equal(after, await ReadState());

        async Task<HttpResponseMessage> Update(Guid version, string displayName)
        {
            using var content = JsonContent.Create(new
            {
                UserId = target.Id, Version = version, Entity = new { DisplayName = displayName }
            }, options: JsonSerializerOptions.Default);
            return await api.PostAsync(WritePath, content, Cancellation);
        }

        async Task<WriteState> ReadState()
        {
            command.CommandText = """
                SELECT u.Version, u.DisplayName, u.SecurityRevision, c.Generation, c.Enabled,
                    (SELECT Generation FROM dbo.PermissionGeneration WHERE Id = 1),
                    CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM #ManagedOriginalCredential snapshot
                        WHERE CONVERT(varbinary(max), u.PasswordHash) = CONVERT(varbinary(max), snapshot.PasswordHash)
                        AND CONVERT(varbinary(max), u.PasswordSalt) = CONVERT(varbinary(max), snapshot.PasswordSalt))
                        THEN 1 ELSE 0 END),
                    CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.UserPermissions
                        WHERE UserId = @actor AND PermissionKey = 'Administration:Security' AND Granted = 1)
                        THEN 1 ELSE 0 END),
                    (SELECT COUNT(*) FROM auth.TokenFamilies WHERE ClientId = @client AND Subject = @subject AND RevokedAt IS NULL),
                    (SELECT COUNT(*) FROM auth.TokenFamilies WHERE ClientId = @client AND Subject = @subject AND RevokedAt IS NOT NULL),
                    (SELECT COUNT(*) FROM dbo.AdministrationAudit WHERE TargetId = @target AND ActorUserId = @actor AND Operation = 'UserUpdate'),
                    (SELECT MAX(ChangedFields) FROM dbo.AdministrationAudit WHERE TargetId = @target AND ActorUserId = @actor AND Operation = 'UserUpdate')
                FROM dbo.Users u CROSS JOIN auth.ManagedClients c WHERE u.UserId = @target AND c.ClientId = @client;
                """;
            await using var data = await command.ExecuteReaderAsync(Cancellation);
            Assert.True(await data.ReadAsync(Cancellation));
            return new(data.GetGuid(0), data.GetString(1), data.GetInt64(2), data.GetInt64(3), data.GetBoolean(4),
                data.GetInt64(5), data.GetBoolean(6), data.GetBoolean(7), data.GetInt32(8), data.GetInt32(9), data.GetInt32(10),
                data.IsDBNull(11) ? null : data.GetString(11));
        }

        async Task WaitForRegistryLock()
        {
            using var probe = sql.CreateCommand();
            probe.CommandText = """
                SELECT COUNT(*) FROM sys.dm_exec_requests r
                    CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) t
                WHERE r.database_id = DB_ID() AND r.blocking_session_id > 0
                    AND r.wait_type LIKE N'LCK[_]M[_]%'
                    AND t.text LIKE N'%FROM auth.ManagedClients WITH (XLOCK, HOLDLOCK)%';
                """;
            using var bounded = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
            bounded.CancelAfter(TimeSpan.FromSeconds(10));
            using var poll = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
            do
            {
                if (Equals(1, await probe.ExecuteScalarAsync(bounded.Token)))
                    return;
                if (reconcile?.IsCompleted == true)
                {
                    await reconcile;
                    Assert.Fail("Managed client reconciliation completed before the administration write released its SQL locks.");
                }
            }
            while (await poll.WaitForNextTickAsync(bounded.Token));
        }

        void Receipt(string stage, object state) =>
            output.WriteLine(JsonSerializer.Serialize(new { Proof = "managed-client-ordering", MutationFirst = mutationFirst, Stage = stage, State = state }));
    }

    private static string? ErrorCode(JsonDocument json) =>
        json.RootElement.TryGetProperty("Error", out var error) && error.ValueKind == JsonValueKind.Object
            ? error.GetProperty("Code").GetString() : null;

    private static void AssertInvalidTokenChallenge(HttpResponseMessage response) =>
        Assert.Contains(response.Headers.WwwAuthenticate, value => value.Scheme == "Bearer" &&
            value.Parameter?.Contains("invalid_token", StringComparison.Ordinal) == true);

    private sealed record WriteState(Guid Version, string DisplayName, long SecurityRevision, long Generation, bool Enabled,
        long PermissionGeneration, bool CredentialUnchanged, bool ActorSecurityGrant, int CurrentFamilies,
        int RevokedFamilies, int AuditCount, string? AuditFields);
}

public sealed class ManagedAdministrationAuthenticationFixture() : ManagedClientAuthenticationFixture(enableAdministration: true)
{
    protected override async Task ApplyAuthenticationMigrationsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await base.ApplyAuthenticationMigrationsAsync(services, cancellationToken);
        await using var scope = services.CreateAsyncScope();
        var provision = scope.ServiceProvider.GetRequiredService<AdministrationBootstrap>();
        provision.Apply(() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));
        Assert.True(await provision.IsReadyAsync(cancellationToken));
    }
}
