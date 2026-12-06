using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serenity;
using Serenity.Data;
using Serenity.Services;
using SerenityApi.Administration;
using SerenityApi.Sdk;
using AdminRoleReferenceResponse = SerenityApi.Administration.AdminRoleReferenceResponse;
using System.Diagnostics;
using System.Net;
using SerenityApi.Authentication;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class RoleReferenceSqlTests(RoleReferenceFixture fixture, ITestOutputHelper output)
    : IClassFixture<RoleReferenceFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SqlSnapshotUsesCommittedLocksAtTheFiveHundredRowBoundary()
    {
        await using var sql = await OpenSql();
        await Execute(sql, "DELETE FROM dbo.Roles;");
        var clock = new Clock();
        using var cache = new AdminRoleReference(clock, fixture.Logger);
        using (var options = sql.CreateCommand())
        {
            options.CommandText = """
                SELECT snapshot_isolation_state_desc, is_read_committed_snapshot_on
                FROM sys.databases WHERE database_id = DB_ID();
                """;
            await using var reader = await options.ExecuteReaderAsync(Cancellation);
            Assert.True(await reader.ReadAsync(Cancellation));
            output.WriteLine($"SQL database snapshot isolation {reader.GetString(0)}, RCSI {reader.GetBoolean(1)}. Role query uses TABLOCK, HOLDLOCK.");
        }

        var actor = await CreateUser(fixture, "reference-fallback", allowRead: false);
        await ChangePermission(sql,
            "INSERT INTO dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@user, 'Administration:Security', 1);",
            actor.Id, roleId: 0);
        using var api = await SignIn(actor);
        var coldHttp = await api.Client.AdminRoleReferenceAsync(new(), Cancellation);
        Assert.Empty(coldHttp.Entities);
        Assert.False(coldHttp.Unchanged);

        using var queries = new LookupCommandObserver(fixture.DatabaseName, "SELECT TOP (501)");
        var coldStarted = Stopwatch.GetTimestamp();
        var empty = await Read(cache);
        output.WriteLine($"empty cold: {queries.Count} Role SELECT, {Stopwatch.GetElapsedTime(coldStarted).TotalMilliseconds:F2} ms");
        Assert.Empty(empty.Entities);
        Assert.Equal("v1.273e231fa8f1da23cd5b3642e1e0689b841458fc89ac3905b45ba0e716bb677d", empty.Revision);
        Assert.Equal("v1.d12f5cc790254c7ce9587ed8863cb20a6e165f4e258ec2f52f19af2853178571",
            AdminRoleReference.RevisionFor([new(5, "Điều phối"), new(9, "Quản trị kho")]));

        await Execute(sql, "INSERT dbo.Roles (RoleName) VALUES (N'Catalog 000');");
        clock.Advance(59);
        var warmStarted = Stopwatch.GetTimestamp();
        Assert.True((await Read(cache, empty.Revision)).Unchanged);
        output.WriteLine($"warm: {queries.Count - 1} additional Role SELECT, {Stopwatch.GetElapsedTime(warmStarted).TotalMilliseconds:F2} ms");
        Assert.Equal(1, queries.Count);
        clock.Advance(1);
        var expiredStarted = Stopwatch.GetTimestamp();
        var single = await Read(cache);
        Assert.Single(single.Entities);
        Assert.Equal(2, queries.Count);
        output.WriteLine($"expired: 1 additional Role SELECT, {Stopwatch.GetElapsedTime(expiredStarted).TotalMilliseconds:F2} ms");

        await Execute(sql, "INSERT dbo.Roles (RoleName) VALUES (N'Catalog A'), (N'Catalog B');");
        cache.Invalidate();
        Assert.Equal(3, (await Read(cache)).Entities.Count);
        var invalidatedStarted = Stopwatch.GetTimestamp();
        await Execute(sql, """
            WITH n AS (SELECT TOP (497) ROW_NUMBER() OVER (ORDER BY a.object_id, b.object_id) AS number
               FROM sys.all_objects a CROSS JOIN sys.all_objects b)
            INSERT dbo.Roles (RoleName) SELECT CONCAT(N'Catalog synthetic ', number) FROM n;
            """);
        cache.Invalidate();
        var before = await Read(cache);
        Assert.Equal(500, before.Entities.Count);
        Assert.Equal(4, queries.Count);
        output.WriteLine($"500 after invalidate: 1 additional Role SELECT, {Stopwatch.GetElapsedTime(invalidatedStarted).TotalMilliseconds:F2} ms (including seed)");

        using var restart = new AdminRoleReference(clock, fixture.Logger);
        Assert.True((await Read(restart, before.Revision)).Unchanged);
        await using var writer = await OpenSql();
        await using (var tx = (SqlTransaction)await writer.BeginTransactionAsync(Cancellation))
        {
            await Execute(writer, """
                UPDATE dbo.Roles SET RoleName = N'Catalog renamed' WHERE RoleName = N'Catalog 000';
                DELETE FROM dbo.Roles WHERE RoleName = N'Catalog A';
                INSERT dbo.Roles (RoleName) VALUES (N'Catalog committed A'), (N'Catalog committed B');
                """, tx);
            cache.Invalidate();
            var overflowStarted = Stopwatch.GetTimestamp();
            var blocked = Read(cache);
            await WaitForBlockedSelect(sql, writer.ServerProcessId, blocked);
            await tx.CommitAsync(Cancellation);
            var overflow = await Assert.ThrowsAsync<ValidationError>(() => blocked);
            Assert.Equal("ReferenceCatalogTooLarge", overflow.ErrorCode);
            Assert.Equal(6, queries.Count);
            output.WriteLine($"501 after concurrent commit: 1 Role SELECT, {Stopwatch.GetElapsedTime(overflowStarted).TotalMilliseconds:F2} ms (including lock wait)");
        }

        await using (var tx = (SqlTransaction)await writer.BeginTransactionAsync(Cancellation))
        {
            await Execute(writer, """
                UPDATE dbo.Roles SET RoleName = N'Catalog dirty' WHERE RoleName = N'Catalog renamed';
                DELETE FROM dbo.Roles WHERE RoleName IN (N'Catalog committed A', N'Catalog committed B');
                """, tx);
            var blocked = Read(cache);
            await WaitForBlockedSelect(sql, writer.ServerProcessId, blocked);
            await tx.RollbackAsync(Cancellation);
            Assert.Equal("ReferenceCatalogTooLarge", (await Assert.ThrowsAsync<ValidationError>(() => blocked)).ErrorCode);
            Assert.Equal(7, queries.Count);
        }

        fixture.Host.Services.GetRequiredService<AdminRoleReference>().Invalidate();
        var httpError = await Assert.ThrowsAsync<ApiError>(() => api.Client.AdminRoleReferenceAsync(new(), Cancellation));
        Assert.Equal(HttpStatusCode.Conflict, httpError.Status);
        Assert.Equal("ReferenceCatalogTooLarge", httpError.ServiceError?.Code);
        var page = await api.Client.AdminRoleLookupAsync(new() { Search = "Catalog committed", Take = 1 }, Cancellation);
        Assert.True(page.More);
        Assert.Equal("Catalog committed A", Assert.Single(page.Entities).RoleName);

        await Execute(writer, "DELETE FROM dbo.Roles WHERE RoleName = N'Catalog committed B';");
        var after = await Read(cache);
        Assert.Equal(500, after.Entities.Count);
        Assert.Contains(after.Entities, row => row.RoleName == "Catalog renamed");
        Assert.DoesNotContain(after.Entities, row => row.RoleName is "Catalog 000" or "Catalog A" or "Catalog dirty");
        Assert.NotEqual(before.Revision, after.Revision);

        clock.Advance(60);
        // A blocked catalog times out on the real 5s command and cannot return the expired data.
        await using (var tx = (SqlTransaction)await writer.BeginTransactionAsync(Cancellation))
        {
            await Execute(writer, "SELECT COUNT(*) FROM dbo.Roles WITH (TABLOCKX, HOLDLOCK);", tx);
            var failure = await Assert.ThrowsAsync<SecurityAuthorityUnavailableException>(() => Read(cache, after.Revision));
            Assert.Equal(-2, Assert.IsType<SqlException>(failure.InnerException).Number);
            await tx.RollbackAsync(Cancellation);
        }
        Assert.Equal(after.Revision, (await Read(cache)).Revision);

        var hostCache = fixture.Host.Services.GetRequiredService<AdminRoleReference>();
        hostCache.Invalidate();
        await using (var tx = (SqlTransaction)await writer.BeginTransactionAsync(Cancellation))
        {
            await Execute(writer, "SELECT COUNT(*) FROM dbo.Roles WITH (TABLOCKX, HOLDLOCK);", tx);
            var seen = queries.Count;
            var unavailable = await Assert.ThrowsAsync<ApiError>(() =>
                api.Client.AdminRoleReferenceAsync(new() { KnownRevision = after.Revision }, Cancellation));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.Status);
            Assert.Equal("SecurityAuthorityUnavailable", unavailable.ServiceError?.Code);
            Assert.Equal(seen + 1, queries.Count);
            await tx.RollbackAsync(Cancellation);
        }
        var http = await api.Client.AdminRoleReferenceAsync(new(), Cancellation);
        Assert.Equal(after.Revision, http.Revision);
        Assert.Equal(500, http.Entities.Length);
        Assert.Equal(after.Entities.Select(row => (row.RoleId, row.RoleName)),
            http.Entities.Select(row => (row.RoleId, row.RoleName)));

        await using var newHost = fixture.CreateHost();
        using var newHttp = newHost.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost")
        });
        using var restartedTransport = new ApiTransport(newHttp, _ => ValueTask.FromResult(api.AccessToken));
        var restarted = await new ApiClient(restartedTransport)
            .AdminRoleReferenceAsync(new() { KnownRevision = after.Revision }, Cancellation);
        Assert.True(restarted.Unchanged);
        Assert.Empty(restarted.Entities);

        await Execute(sql, "DELETE FROM dbo.Roles;");
        fixture.Host.Services.GetRequiredService<AdminRoleReference>().Invalidate();
    }

    [Fact]
    public async Task WriterCommitFencesRefillsAndSurvivesPostCommitInvalidationFailure()
    {
        var actor = await CreateUser(fixture, "reference-writer", allowRead: true);
        var target = await CreateUser(fixture, "reference-writer-target", allowRead: false);
        await using var sql = await OpenSql();
        await ChangePermission(sql,
            "INSERT INTO dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@user, 'Administration:Security', 1);",
            actor.Id, roleId: 0);
        using var api = await SignIn(actor);
        var reference = fixture.Host.Services.GetRequiredService<AdminRoleReference>();
        using var queries = new LookupCommandObserver(fixture.DatabaseName, "SELECT TOP (501)");
        var cold = await api.Client.AdminRoleReferenceAsync(new(), Cancellation);
        var role = await api.Client.AdminRoleCreateAsync(new() { RoleName = "Reference original" }, Cancellation);
        var created = await api.Client.AdminRoleReferenceAsync(new() { KnownRevision = cold.Revision }, Cancellation);
        Assert.False(created.Unchanged);
        Assert.Contains(created.Entities, x => x.RoleId == role.RoleId);

        var noOp = await api.Client.AdminRoleUpdateAsync(new()
        {
            RoleId = role.RoleId, Version = role.Version, Entity = new() { RoleName = "Reference original" }
        }, Cancellation);
        Assert.Equal(role.Version, noOp.Version);
        await Assert.ThrowsAsync<ApiError>(() => api.Client.AdminRoleUpdateAsync(new()
        {
            RoleId = role.RoleId, Version = Guid.NewGuid(), Entity = new() { RoleName = "Reference conflict" }
        }, Cancellation));
        var user = await api.Client.AdminUserRoleListAsync(new() { UserId = target.Id }, Cancellation);
        var assigned = await api.Client.AdminUserRoleUpdateAsync(new()
        {
            UserId = target.Id, Version = user.Version, RoleIds = [role.RoleId]
        }, Cancellation);
        Assert.Equal(HttpStatusCode.Conflict, (await Assert.ThrowsAsync<ApiError>(() =>
            api.Client.AdminRoleDeleteAsync(new() { RoleId = role.RoleId, Version = role.Version }, Cancellation))).Status);
        Assert.True((await api.Client.AdminRoleReferenceAsync(new() { KnownRevision = created.Revision }, Cancellation)).Unchanged);
        Assert.Equal(2, queries.Count);

        reference.Invalidate();
        var readFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loads = 0;
        var inFlight = reference.ReadAsync(async token =>
        {
            using var connection = NewConnection();
            var rows = await AdministrationReader.ReadRoleReferenceAsync(connection, token);
            if (Interlocked.Increment(ref loads) == 1)
            {
                Assert.Contains(rows, row => row.RoleName == "Reference original");
                readFinished.SetResult();
                await release.Task.WaitAsync(token);
            }
            return rows;
        }, null, Cancellation);
        if (await Task.WhenAny(readFinished.Task, inFlight).WaitAsync(Cancellation) == inFlight)
            await inFlight;
        var waiting = Read(reference);
        Assert.False(waiting.IsCompleted);
        Assert.Equal(3, queries.Count);
        try
        {
            role = await api.Client.AdminRoleUpdateAsync(new()
            {
                RoleId = role.RoleId, Version = role.Version, Entity = new() { RoleName = "Reference renamed" }
            }, Cancellation);
        }
        finally
        {
            release.TrySetResult();
        }
        var fresh = await inFlight;
        Assert.Equal(fresh.Revision, (await waiting).Revision);
        Assert.Equal(2, loads);
        Assert.Equal(4, queries.Count);
        Assert.Contains(fresh.Entities, row => row.RoleName == "Reference renamed");
        Assert.DoesNotContain(fresh.Entities, row => row.RoleName == "Reference original");

        var permission = await api.Client.AdminRolePermissionUpdateAsync(new()
        {
            RoleId = role.RoleId, Version = role.Version, PermissionKeys = ["Warehouse:Read"]
        }, Cancellation);
        await api.Client.AdminUserRoleUpdateAsync(new()
        {
            UserId = target.Id, Version = assigned.Version, RoleIds = []
        }, Cancellation);
        Assert.True((await api.Client.AdminRoleReferenceAsync(new() { KnownRevision = fresh.Revision }, Cancellation)).Unchanged);
        Assert.Equal(4, queries.Count);

        fixture.Logger.FailNext = true;
        await api.Client.AdminRoleDeleteAsync(new() { RoleId = role.RoleId, Version = permission.Version }, Cancellation);
        Assert.Equal(1, fixture.Logger.Failures);
        using var committed = sql.CreateCommand();
        committed.CommandText = "SELECT COUNT(*) FROM dbo.Roles WHERE RoleId = @id;";
        committed.Parameters.AddWithValue("@id", role.RoleId);
        Assert.Equal(0, await committed.ExecuteScalarAsync(Cancellation));
        var deleted = await api.Client.AdminRoleReferenceAsync(new() { KnownRevision = fresh.Revision }, Cancellation);
        Assert.False(deleted.Unchanged);
        Assert.DoesNotContain(deleted.Entities, row => row.RoleId == role.RoleId);
        await api.Client.AdminRoleReferenceAsync(new(), Cancellation);
        Assert.Equal(6, queries.Count);
        output.WriteLine("Create, no-op, Version conflict, failed Delete, concurrent refill and committed Delete with invalidation fault verified.");
    }

    private async Task<AdminRoleReferenceResponse> Read(AdminRoleReference cache, string? revision = null)
    {
        using var connection = NewConnection();
        return await cache.ReadAsync(connection, revision, Cancellation);
    }

    private System.Data.IDbConnection NewConnection() =>
        fixture.Host.Services.GetRequiredService<ISqlConnections>().NewByKey("Default");

    private async Task<SignedClient> SignIn(FixtureUser actor)
    {
        using var browser = fixture.CreateClient();
        var auth = AuthorizationRequest.Create(scope: "administration.read administration.write");
        var code = await GrantCode(browser, actor, auth);
        using var exchange = await ExchangeCode(browser, code, auth.Verifier);
        using var tokens = await ReadJson(exchange);
        var accessToken = tokens.RootElement.GetProperty("access_token").GetString()!;
        return new(new ApiTransport(fixture.CreateClient(), _ => ValueTask.FromResult(accessToken)), accessToken);
    }

    private async Task<SqlConnection> OpenSql()
    {
        var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        return sql;
    }

    private static async Task Execute(SqlConnection sql, string statement, SqlTransaction? tx = null)
    {
        using var command = sql.CreateCommand();
        command.Transaction = tx;
        command.CommandText = statement;
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private static async Task WaitForBlockedSelect(SqlConnection observer, int writer, Task request)
    {
        using var probe = observer.CreateCommand();
        probe.CommandText = """
            SELECT COUNT(*) FROM sys.dm_exec_requests r CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) t
            WHERE r.database_id = DB_ID() AND r.blocking_session_id = @writer
                AND r.wait_type LIKE 'LCK[_]M[_]%' AND t.text LIKE '%WITH (TABLOCK, HOLDLOCK)%';
            """;
        probe.Parameters.AddWithValue("@writer", writer);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        using var poll = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        do
        {
            Assert.False(request.IsCompleted);
            if (Equals(1, await probe.ExecuteScalarAsync(timeout.Token)))
                return;
        }
        while (await poll.WaitForNextTickAsync(timeout.Token));
    }

    private sealed class SignedClient(ApiTransport transport, string accessToken) : IDisposable
    {
        public string AccessToken { get; } = accessToken;
        public ApiClient Client { get; } = new(transport);
        public void Dispose() => transport.Dispose();
    }

    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public void Advance(int seconds) => ticks += TimeSpan.FromSeconds(seconds).Ticks;
    }
}

public sealed class RoleReferenceFixture : AuthenticationFixture
{
    internal FailingLogger Logger { get; } = new();

    protected override void ConfigureHostServices(IServiceCollection services) => services.AddSingleton<ILogger<AdminRoleReference>>(Logger);

    internal sealed class FailingLogger : ILogger<AdminRoleReference>
    {
        public bool FailNext { get; set; }
        public int Failures { get; private set; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!FailNext)
                return;
            FailNext = false;
            Failures++;
            throw new InvalidOperationException("Synthetic post-commit invalidation diagnostic failure.");
        }
    }
}
