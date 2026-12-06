using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using Microsoft.AspNetCore;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using SerenityApi.Authentication;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed partial class RefreshLifecycleTests(RefreshLifecycleFixture fixture) : IClassFixture<RefreshLifecycleFixture>
{
    private const string ClientId = "sapi-web-probe";
    private const string Callback = "http://127.0.0.1:4173/callback";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RedeemedRefreshIsRejectedImmediatelyAndOnlyItsFamilyIsBlocked()
    {
        fixture.Clock.Reset();
        Assert.Null(fixture.Host.Services.GetRequiredService<IOptionsMonitor<OpenIddictServerOptions>>()
            .CurrentValue.RefreshTokenReuseLeeway);
        var user = await CreateUser(fixture, "strict-refresh", allowRead: true);
        var original = await SignIn(user);
        var otherFamily = await SignIn(user);
        using var client = fixture.CreateClient();

        var descendant = await Rotate(client, original.RefreshToken);
        await AssertApiStatus(client, descendant.AccessToken, HttpStatusCode.OK);

        await AssertRefreshRejected(client, original.RefreshToken);
        await AssertApiStatus(client, descendant.AccessToken, HttpStatusCode.Unauthorized);
        await AssertRefreshRejected(client, descendant.RefreshToken);
        await AssertApiStatus(client, otherFamily.AccessToken, HttpStatusCode.OK);
        await Rotate(client, otherFamily.RefreshToken);
    }

    [Fact]
    public async Task AccessExpiresAtFiveMinutesAndApiUseDoesNotMoveTheSevenDayIdleDeadline()
    {
        fixture.Clock.Reset();
        var user = await CreateUser(fixture, "idle", allowRead: true);
        var start = fixture.Clock.GetUtcNow();
        var tokens = await SignIn(user);
        Assert.Equal(300, tokens.ExpiresIn);
        using var client = fixture.CreateClient();

        fixture.Clock.Advance(TimeSpan.FromSeconds(299));
        await AssertApiStatus(client, tokens.AccessToken, HttpStatusCode.OK);
        Assert.Equal(start.AddDays(7), (await ReadFamily(user)).IdleExpiresAt);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        await AssertApiStatus(client, tokens.AccessToken, HttpStatusCode.Unauthorized);
        fixture.Clock.Advance(TimeSpan.FromDays(7) - TimeSpan.FromMinutes(5));
        await AssertRefreshRejected(client, tokens.RefreshToken);
    }

    [Fact]
    public async Task RollingRefreshAndRestartPreserveTheOriginalThirtyDayDeadline()
    {
        fixture.Clock.Reset();
        var user = await CreateUser(fixture, "absolute", allowRead: true);
        var start = fixture.Clock.GetUtcNow();
        var tokens = await SignIn(user);
        var initialFamily = await ReadFamily(user);
        Assert.Equal(start, initialFamily.CreatedAt);
        Assert.Equal(start.AddDays(30), initialFamily.AbsoluteExpiresAt);
        Assert.Equal(start.AddDays(7), initialFamily.IdleExpiresAt);
        using (var client = fixture.CreateClient())
        {
            for (var rotation = 1; rotation <= 4; rotation++)
            {
                fixture.Clock.Advance(TimeSpan.FromDays(6));
                tokens = await Rotate(client, tokens.RefreshToken);
                Assert.Equal(300, tokens.ExpiresIn);
            }
        }

        await fixture.RestartAsync(Cancellation);
        fixture.Clock.Advance(TimeSpan.FromDays(6) - TimeSpan.FromMinutes(2));
        using var restartedClient = fixture.CreateClient();
        var nearDeadline = await Rotate(restartedClient, tokens.RefreshToken);
        Assert.Equal(120, nearDeadline.ExpiresIn);
        var finalFamily = await ReadFamily(user);
        Assert.Equal(initialFamily.Id, finalFamily.Id);
        Assert.Equal(initialFamily.CreatedAt, finalFamily.CreatedAt);
        Assert.Equal(start.AddDays(30), finalFamily.AbsoluteExpiresAt);
        Assert.Equal(finalFamily.AbsoluteExpiresAt, finalFamily.IdleExpiresAt);

        fixture.Clock.Advance(TimeSpan.FromSeconds(119));
        await AssertApiStatus(restartedClient, nearDeadline.AccessToken, HttpStatusCode.OK);
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        await AssertApiStatus(restartedClient, nearDeadline.AccessToken, HttpStatusCode.Unauthorized);
        await AssertRefreshRejected(restartedClient, nearDeadline.RefreshToken);
    }

    [Fact]
    public async Task NewHostAcceptsPreviouslyIssuedEncryptedAccessTokenAndRefreshToken()
    {
        fixture.Clock.Reset();
        var user = await CreateUser(fixture, "restart", allowRead: true);
        var issued = await SignIn(user);
        var originalFamily = await ReadFamily(user);
        Assert.Equal(5, issued.AccessToken.Count(character => character == '.') + 1);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        await fixture.RestartAsync(Cancellation);

        using var restartedClient = fixture.CreateClient();
        await AssertApiStatus(restartedClient, issued.AccessToken, HttpStatusCode.OK);
        var refreshed = await Rotate(restartedClient, issued.RefreshToken);
        await AssertApiStatus(restartedClient, refreshed.AccessToken, HttpStatusCode.OK);
        var familyAfterRestart = await ReadFamily(user);
        Assert.Equal(originalFamily.Id, familyAfterRestart.Id);
        Assert.Equal(originalFamily.AbsoluteExpiresAt, familyAfterRestart.AbsoluteExpiresAt);
        Assert.Equal(originalFamily.RefreshGeneration + 1, familyAfterRestart.RefreshGeneration);
    }

    [Fact]
    public async Task TwoValidatedRefreshRequestsCommitOneRotationThenBlockTheFamily()
    {
        fixture.Clock.Reset();
        var user = await CreateUser(fixture, "competing-refresh", allowRead: true);
        var original = await SignIn(user);
        var before = await ReadFamily(user);
        using var firstClient = fixture.CreateClient();
        using var secondClient = fixture.CreateClient();
        using var race = fixture.BeginRace();
        var first = Refresh(firstClient, original.RefreshToken);
        var second = Refresh(secondClient, original.RefreshToken);
        try
        {
            await race.BothValidated.Task.WaitAsync(TimeSpan.FromSeconds(15), Cancellation);
            Assert.Equal(2, race.Requests.Select(request => request.ContextId).Distinct().Count());
            Assert.Equal(2, race.Requests.Select(request => request.ConnectionId).Distinct().Count());
            Assert.Equal(before, await ReadFamily(user));
            Assert.Equal(new ProtocolState(1, 0, 1, 1, 1), await ReadProtocolState(user));
        }
        finally
        {
            race.Release.TrySetResult();
        }

        using var firstResponse = await first;
        using var secondResponse = await second;
        var responses = new[] { firstResponse, secondResponse };
        var winner = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
        var rejected = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
        var descendant = await ReadTokenPair(winner);
        await AssertGrantError(rejected);

        var after = await ReadFamily(user);
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.RefreshGeneration + 1, after.RefreshGeneration);
        Assert.Equal(fixture.Clock.GetUtcNow(), after.RevokedAt);
        var protocol = await ReadProtocolState(user);
        Assert.Equal(2, protocol.RefreshEntries);
        Assert.Equal(1, protocol.RedeemedRefreshEntries);
        await AssertApiStatus(firstClient, descendant.AccessToken, HttpStatusCode.Unauthorized);
        await AssertRefreshRejected(secondClient, descendant.RefreshToken);
    }

    [Fact]
    public async Task FailedReplacementWriteRollsBackRedeemAndFamilyUpdate()
    {
        fixture.Clock.Reset();
        var user = await CreateUser(fixture, "replace-rollback", allowRead: true);
        var original = await SignIn(user);
        var familyBefore = await ReadFamily(user);
        var storeBefore = await ReadProtocolState(user);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        using var client = fixture.CreateClient();

        // The official store can still redeem the original row. SQL only refuses a new,
        // unredeemed refresh row while this fixture owns the constraint.
        await ExecuteSql("""
            ALTER TABLE auth.OpenIddictTokens WITH NOCHECK ADD CONSTRAINT CK_Test_RejectRefreshReplacement
                CHECK ([Type] <> 'urn:ietf:params:oauth:token-type:refresh_token' OR [RedemptionDate] IS NOT NULL);
            """);
        try
        {
            var errorsBefore = fixture.ProtocolFailures.ReplacementErrors;
            using var failed = await Refresh(client, original.RefreshToken);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
            using var error = await ReadJson(failed);
            Assert.Equal("temporarily_unavailable", error.RootElement.GetProperty("error").GetString());
            Assert.Equal(errorsBefore + 1, fixture.ProtocolFailures.ReplacementErrors);
            Assert.Equal(familyBefore, await ReadFamily(user));
            Assert.Equal(storeBefore, await ReadProtocolState(user));
        }
        finally
        {
            await ExecuteSql("ALTER TABLE auth.OpenIddictTokens DROP CONSTRAINT CK_Test_RejectRefreshReplacement;");
        }

        // This retry follows a confirmed SQL rollback in a test fixture. Probe clients
        // do not have that information when they lose a response.
        var descendant = await Rotate(client, original.RefreshToken);
        var familyAfter = await ReadFamily(user);
        Assert.Equal(familyBefore.RefreshGeneration + 1, familyAfter.RefreshGeneration);
        Assert.Equal(fixture.Clock.GetUtcNow().AddDays(7), familyAfter.IdleExpiresAt);
        await AssertApiStatus(client, descendant.AccessToken, HttpStatusCode.OK);
    }

    [Fact]
    public async Task DurableFamilyGuardBlocksDescendantsEvenWhenSqlRefusesProtocolRevocation()
    {
        fixture.Clock.Reset();
        var user = await CreateUser(fixture, "failed-cleanup", allowRead: true);
        var original = await SignIn(user);
        using var client = fixture.CreateClient();
        var descendant = await Rotate(client, original.RefreshToken);
        await AssertApiStatus(client, descendant.AccessToken, HttpStatusCode.OK);

        FamilyState pendingBeforeRecovery;
        await ExecuteSql("""
            ALTER TABLE auth.OpenIddictAuthorizations WITH NOCHECK ADD CONSTRAINT CK_Test_RejectGrantRevocation
                CHECK ([Status] <> 'revoked');
            ALTER TABLE auth.OpenIddictTokens WITH NOCHECK ADD CONSTRAINT CK_Test_RejectTokenRevocation
                CHECK ([Status] <> 'revoked');
            """);
        try
        {
            var errorsBeforeReplay = fixture.ProtocolFailures.RevocationErrors;
            await AssertRefreshRejected(client, original.RefreshToken);
            Assert.True(fixture.ProtocolFailures.RevocationErrors > errorsBeforeReplay,
                "Expected SQL Server to reject a protocol-store revocation operation.");
            var pending = await ReadFamily(user);
            Assert.Equal(fixture.Clock.GetUtcNow(), pending.RevokedAt);
            Assert.True(pending.CleanupAttempts >= 1);
            Assert.Null(pending.CleanupCompletedAt);
            Assert.Equal(new ProtocolState(2, 1, 1, 1, 2), await ReadProtocolState(user));
            Assert.Contains(fixture.CleanupLogs.Entries, entry =>
                entry.Level == LogLevel.Warning && !entry.HasException && !entry.HasSqlConstraintText &&
                entry.Fields.GetValueOrDefault("TokenFamilyId") is Guid id && id == pending.Id &&
                entry.Fields.GetValueOrDefault("Attempt") is int attempt && attempt >= 1 && attempt <= pending.CleanupAttempts &&
                entry.Fields.GetValueOrDefault("FailureCategory") is "SqlServer" &&
                entry.Fields.GetValueOrDefault("SqlErrorNumber") is 547);

            await fixture.RestartAsync(Cancellation);
            using var restartedClient = fixture.CreateClient();
            await AssertApiStatus(restartedClient, descendant.AccessToken, HttpStatusCode.Unauthorized);
            await AssertRefreshRejected(restartedClient, descendant.RefreshToken);
            pendingBeforeRecovery = await ReadFamily(user);
            Assert.True(pendingBeforeRecovery.CleanupAttempts >= pending.CleanupAttempts);
            Assert.Equal(pending with { CleanupAttempts = pendingBeforeRecovery.CleanupAttempts }, pendingBeforeRecovery);
            Assert.Equal(new ProtocolState(2, 1, 1, 1, 2), await ReadProtocolState(user));
            await using var pendingScope = fixture.Host.Services.CreateAsyncScope();
            var pendingCleanup = pendingScope.ServiceProvider.GetRequiredService<TokenFamilyCleanup>();
            Assert.Contains(pendingBeforeRecovery.Id, await pendingCleanup.GetPendingAsync(Cancellation));
        }
        finally
        {
            await ExecuteSql("""
                ALTER TABLE auth.OpenIddictAuthorizations DROP CONSTRAINT CK_Test_RejectGrantRevocation;
                ALTER TABLE auth.OpenIddictTokens DROP CONSTRAINT CK_Test_RejectTokenRevocation;
                """);
        }

        // Wait for the registered hosted worker's normal 30-second polling cycle.
        var elapsed = Stopwatch.StartNew();
        FamilyState completed;
        do
        {
            completed = await ReadFamily(user);
            if (completed.CleanupCompletedAt.HasValue)
                break;

            await Task.Delay(TimeSpan.FromMilliseconds(250), Cancellation);
        }
        while (elapsed.Elapsed < TimeSpan.FromSeconds(45));

        Assert.Equal(pendingBeforeRecovery.RevokedAt, completed.RevokedAt);
        Assert.True(completed.CleanupAttempts > pendingBeforeRecovery.CleanupAttempts);
        Assert.Equal(fixture.Clock.GetUtcNow(), completed.CleanupCompletedAt);
        Assert.Equal(new ProtocolState(2, 1, 0, 0, 0), await ReadProtocolState(user));
    }

    private async Task<TokenPair> SignIn(FixtureUser user)
    {
        using var browser = fixture.CreateClient();
        using var client = fixture.CreateClient();
        var request = AuthorizationRequest.Create(clientId: ClientId, redirectUri: Callback,
            scope: "warehouse.read offline_access");
        var code = await GrantCode(browser, user, request);
        using var response = await ExchangeCode(client, code, request.Verifier, ClientId, Callback);
        return await ReadTokenPair(response);
    }

    private static async Task<TokenPair> Rotate(HttpClient client, string refreshToken)
    {
        using var response = await Refresh(client, refreshToken);
        return await ReadTokenPair(response);
    }

    private static async Task<HttpResponseMessage> Refresh(HttpClient client, string refreshToken)
    {
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = ClientId,
            ["refresh_token"] = refreshToken
        });
        return await client.PostAsync("/connect/token", form, Cancellation);
    }

    private static async Task<TokenPair> ReadTokenPair(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        var access = body.RootElement.GetProperty("access_token").GetString();
        Assert.True(!string.IsNullOrWhiteSpace(access), "Expected an access token.");
        Assert.True(body.RootElement.TryGetProperty("refresh_token", out var refreshProperty),
            "Expected offline access to issue a refresh token.");
        var refresh = refreshProperty.GetString();
        Assert.True(!string.IsNullOrWhiteSpace(refresh), "Expected a refresh token.");
        return new TokenPair(access!, refresh!, body.RootElement.GetProperty("expires_in").GetInt32());
    }

    private static async Task AssertRefreshRejected(HttpClient client, string refreshToken)
    {
        using var response = await Refresh(client, refreshToken);
        await AssertGrantError(response);
    }

    private static async Task AssertGrantError(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Equal("invalid_grant", body.RootElement.GetProperty("error").GetString());
        Assert.False(body.RootElement.TryGetProperty("access_token", out _));
        Assert.False(body.RootElement.TryGetProperty("refresh_token", out _));
    }

    private static async Task AssertApiStatus(HttpClient client, string accessToken, HttpStatusCode expected)
    {
        using var response = await List(client, accessToken);
        Assert.Equal(expected, response.StatusCode);
    }

    private async Task<FamilyState> ReadFamily(FixtureUser user)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Id, CreatedAt, AbsoluteExpiresAt, IdleExpiresAt, RefreshGeneration, RevokedAt,
                CleanupAttempts, CleanupCompletedAt
            FROM auth.TokenFamilies WHERE Subject = @subject AND ClientId = @client
            """;
        command.Parameters.AddWithValue("@subject", user.Id.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@client", ClientId);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await reader.ReadAsync(Cancellation));
        var row = new FamilyState(reader.GetGuid(0), reader.GetDateTimeOffset(1), reader.GetDateTimeOffset(2),
            reader.GetDateTimeOffset(3), reader.GetInt64(4), reader.IsDBNull(5) ? null : reader.GetDateTimeOffset(5),
            reader.GetInt32(6), reader.IsDBNull(7) ? null : reader.GetDateTimeOffset(7));
        Assert.False(await reader.ReadAsync(Cancellation));
        return row;
    }

    private async Task<ProtocolState> ReadProtocolState(FixtureUser user)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*), COUNT(RedemptionDate),
                COUNT(CASE WHEN tok.Status = 'valid' THEN 1 END),
                (SELECT COUNT(*) FROM auth.OpenIddictAuthorizations a
                    WHERE a.Subject = @subject AND a.Status = 'valid'),
                (SELECT COUNT(*) FROM auth.OpenIddictTokens a
                    WHERE a.Subject = @subject AND a.Type = @accessType AND a.Status = 'valid')
            FROM auth.OpenIddictTokens tok
            WHERE tok.Subject = @subject AND tok.Type = @refreshType
            """;
        command.Parameters.AddWithValue("@subject", user.Id.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@refreshType", OpenIddictConstants.TokenTypeIdentifiers.RefreshToken);
        command.Parameters.AddWithValue("@accessType", OpenIddictConstants.TokenTypeIdentifiers.AccessToken);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await reader.ReadAsync(Cancellation));
        return new ProtocolState(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3),
            reader.GetInt32(4));
    }

    private async Task ExecuteSql(string statement)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var command = connection.CreateCommand();
        command.CommandText = statement;
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private sealed record TokenPair(string AccessToken, string RefreshToken, int ExpiresIn);
    private sealed record FamilyState(Guid Id, DateTimeOffset CreatedAt, DateTimeOffset AbsoluteExpiresAt,
        DateTimeOffset IdleExpiresAt, long RefreshGeneration, DateTimeOffset? RevokedAt,
        int CleanupAttempts, DateTimeOffset? CleanupCompletedAt);
    private sealed record ProtocolState(int RefreshEntries, int RedeemedRefreshEntries,
        int ValidRefreshEntries, int ValidGrants, int ValidAccessEntries);
}

public sealed class RefreshLifecycleFixture : AuthenticationFixture
{
    internal TestSessionClock Clock { get; } = new();
    internal ProtocolFailureObserver ProtocolFailures { get; } = new();
    internal CleanupLogCapture CleanupLogs { get; } = new();
    private RefreshRace? race;

    internal RefreshRace BeginRace()
    {
        var activeRace = new RefreshRace(() => Volatile.Write(ref race, null));
        Volatile.Write(ref race, activeRace);
        return activeRace;
    }

    protected override void ConfigureHostServices(IServiceCollection services)
    {
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton<ILogger<TokenFamilyCleanup>>(CleanupLogs);
        services.ConfigureDbContext<AuthDbContext>(options => options.AddInterceptors(ProtocolFailures));
        services.AddOpenIddict().AddServer(server => server
            .AddEventHandler<OpenIddictServerEvents.ProcessSignInContext>(handler => handler
                .SetOrder(OpenIddictServerHandlers.RedeemTokenEntry.Descriptor.Order - 1_500)
                .UseInlineHandler(context =>
                {
                    var activeRace = Volatile.Read(ref race);
                    if (activeRace is null || context.Request?.IsRefreshTokenGrantType() is not true)
                        return ValueTask.CompletedTask;

                    var request = context.Transaction.GetHttpRequest()!;
                    var database = request.HttpContext.RequestServices.GetRequiredService<AuthDbContext>();
                    return activeRace.WaitAsync(database, context.CancellationToken);
                })));
    }
}

internal sealed class CleanupLogCapture : ILogger<TokenFamilyCleanup>
{
    public ConcurrentQueue<Entry> Entries { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel) && state is IEnumerable<KeyValuePair<string, object?>> fields)
        {
            var hasSqlConstraintText = formatter(state, exception).Contains("CK_Test_Reject", StringComparison.Ordinal);
            Entries.Enqueue(new Entry(logLevel, fields.ToDictionary(), exception is not null, hasSqlConstraintText));
        }
    }

    public sealed record Entry(LogLevel Level, IReadOnlyDictionary<string, object?> Fields,
        bool HasException, bool HasSqlConstraintText);
}

internal sealed class TestSessionClock : TimeProvider
{
    private static readonly long EpochTicks = DateTimeOffset.FromUnixTimeSeconds(
        DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 60).UtcTicks;
    private long utcTicks = EpochTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref utcTicks), TimeSpan.Zero);

    public void Reset() => Interlocked.Exchange(ref utcTicks, EpochTicks);

    public void Advance(TimeSpan duration) => Interlocked.Add(ref utcTicks, duration.Ticks);
}

internal sealed class RefreshRace(Action disarm) : IDisposable
{
    private int arrivals;
    public TaskCompletionSource BothValidated { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public ConcurrentQueue<(Guid ContextId, Guid ConnectionId)> Requests { get; } = new();

    public async ValueTask WaitAsync(AuthDbContext database, CancellationToken cancellationToken)
    {
        await database.Database.OpenConnectionAsync(cancellationToken);
        var connection = (SqlConnection)database.Database.GetDbConnection();
        Requests.Enqueue((database.ContextId.InstanceId, connection.ClientConnectionId));
        if (Interlocked.Increment(ref arrivals) == 2)
            BothValidated.TrySetResult();

        await Release.Task.WaitAsync(cancellationToken);
    }

    public void Dispose()
    {
        disarm();
        Release.TrySetResult();
    }
}

internal sealed class ProtocolFailureObserver : DbCommandInterceptor
{
    private int revocationErrors;
    private int replacementErrors;
    public int RevocationErrors => Volatile.Read(ref revocationErrors);
    public int ReplacementErrors => Volatile.Read(ref replacementErrors);

    public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Exception is SqlException { Number: 547 } sql)
        {
            if (sql.Message.Contains("CK_Test_RejectGrantRevocation", StringComparison.Ordinal) ||
                sql.Message.Contains("CK_Test_RejectTokenRevocation", StringComparison.Ordinal))
                Interlocked.Increment(ref revocationErrors);
            if (sql.Message.Contains("CK_Test_RejectRefreshReplacement", StringComparison.Ordinal))
                Interlocked.Increment(ref replacementErrors);
        }

        return Task.CompletedTask;
    }
}
