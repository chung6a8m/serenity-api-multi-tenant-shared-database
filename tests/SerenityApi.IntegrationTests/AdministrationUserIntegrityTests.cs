using Microsoft.Data.SqlClient;
using SerenityApi.Authentication;
using System.Data;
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
public sealed class AdministrationUserIntegrityTests(AuthenticationFixture fixture, ITestOutputHelper output)
    : IClassFixture<AuthenticationFixture>
{
    private const string UserPath = "/api/v1/Administration/User/";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task EquivalentUsernamesHaveOneCommittedWinner(bool renameFirst, bool renameSecond)
    {
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        var actor = await SeedAdministrator(sql);
        using var api = await Authorize(actor);
        var firstTarget = renameFirst ? await CreateUser(fixture, "first-rename", false) : null;
        var secondTarget = renameSecond ? await CreateUser(fixture, "second-rename", false) : null;
        using var firstIdentity = firstTarget is null ? null : await Authorize(firstTarget, administration: false);
        using var secondIdentity = secondTarget is null ? null : await Authorize(secondTarget, administration: false);
        var firstVersion = firstTarget is null ? (Guid?)null : await Version(api, firstTarget.Id);
        var secondVersion = secondTarget is null ? (Guid?)null : await Version(api, secondTarget.Id);
        var candidate = "Sapi-Race-" + Guid.NewGuid().ToString("N");
        var key = candidate.ToUpperInvariant();
        var variant = (renameFirst, renameSecond) switch
        {
            (false, false) => candidate.ToLowerInvariant(),
            (false, true) => "\t " + candidate.ToLowerInvariant() + "  ",
            _ => "\t " + candidate + "  "
        };
        var before = await ReadCandidates(sql, key, firstTarget?.Id, secondTarget?.Id);
        Assert.DoesNotContain(before, row => row.NormalizedUsername == key);
        var constraint = await ReadSqlJson<UsernameConstraint>(sql, """
            SELECT c.collation_name AS Collation, i.is_unique AS IsUnique, i.is_disabled AS IsDisabled
            FROM sys.indexes i
            JOIN sys.index_columns k ON k.object_id = i.object_id AND k.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = k.object_id AND c.column_id = k.column_id
            WHERE i.object_id = OBJECT_ID('dbo.Users') AND i.name = 'IX_Users_NormalizedUsername'
                AND k.key_ordinal = 1 AND c.name = 'NormalizedUsername'
            FOR JSON PATH, WITHOUT_ARRAY_WRAPPER;
            """);
        Assert.True(constraint.IsUnique);
        Assert.False(constraint.IsDisabled);
        Receipt("username", "before", new { renameFirst, renameSecond, Constraint = constraint, Users = before });

        // A real transaction holds the same lock as both writers. Observe both requests in SQL's
        // wait queue before releasing it, so an early HTTP completion cannot masquerade as overlap.
        await using var blocker = (SqlTransaction)await sql.BeginTransactionAsync(Cancellation);
        using (var hold = sql.CreateCommand())
        {
            hold.Transaction = blocker;
            hold.CommandText = """
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource=N'SerenityApi.Administration',
                    @LockMode=N'Exclusive', @LockOwner=N'Transaction', @LockTimeout=0;
                SELECT @result;
                """;
            Assert.Equal(0, await hold.ExecuteScalarAsync(Cancellation));
        }

        using var race = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        race.CancelAfter(TimeSpan.FromSeconds(15));
        var first = Compete(firstTarget, firstVersion, candidate);
        var second = Compete(secondTarget, secondVersion, variant);
        try
        {
            await WaitForBothSqlWriters(sql, blocker, race.Token);
            Receipt("username", "checkpoint", new { SqlWaiters = 2, BothResponsesPending = true });
            Assert.False(first.IsCompleted);
            Assert.False(second.IsCompleted);
        }
        finally
        {
            await blocker.RollbackAsync(CancellationToken.None);
        }

        using var firstResponse = await first;
        using var secondResponse = await second;
        using var firstBody = await ReadJson(firstResponse);
        using var secondBody = await ReadJson(secondResponse);
        Receipt("username", "http", new { First = Result(firstResponse, firstBody), Second = Result(secondResponse, secondBody) });
        var firstWon = firstResponse.IsSuccessStatusCode;
        var after = await ReadCandidates(sql, key, firstTarget?.Id, secondTarget?.Id);
        var audit = await ReadAudit(sql, actor.Id);
        Receipt("username", "after", new { Users = after, Audit = audit });
        Assert.Equal(HttpStatusCode.OK, (firstWon ? firstResponse : secondResponse).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (firstWon ? secondResponse : firstResponse).StatusCode);
        var winner = (firstWon ? firstBody : secondBody).RootElement;
        Assert.Equal("DuplicateUsername", ErrorCode(firstWon ? secondBody : firstBody));
        var winningId = winner.GetProperty("UserId").GetInt32();
        var winningVersion = winner.GetProperty("Version").GetGuid();

        var stored = Assert.Single(after, row => row.NormalizedUsername == key);
        Assert.Equal(winningId, stored.UserId);
        Assert.Equal(winningVersion, stored.Version);
        Assert.Equal(firstWon || renameFirst ? candidate : candidate.ToLowerInvariant(), stored.Username);
        Assert.True(stored.CredentialPresent);
        var winnerTarget = firstWon ? firstTarget : secondTarget;
        var loserTarget = firstWon ? secondTarget : firstTarget;
        if (winnerTarget is not null)
        {
            Assert.Equal(winnerTarget.Id, winningId);
            Assert.NotEqual(firstWon ? firstVersion : secondVersion, winningVersion);
        }
        if (loserTarget is not null)
            Assert.Equal(Assert.Single(before, row => row.UserId == loserTarget.Id),
                Assert.Single(after, row => row.UserId == loserTarget.Id));
        Assert.Equal(before.Length + (winnerTarget is null ? 1 : 0), after.Length);
        var committed = Assert.Single(audit);
        Assert.Equal(winningId, committed.TargetId);
        Assert.Equal(winnerTarget is null ? "UserCreate" : "UserUpdate", committed.Operation);
        Receipt("username", "ordering", new { FirstCommitted = firstWon, LosingRequestObservedCommittedUsername = true });

        if (firstIdentity is not null)
            await AssertSubject(firstIdentity, firstTarget!.Id);
        if (secondIdentity is not null)
            await AssertSubject(secondIdentity, secondTarget!.Id);

        async Task<HttpResponseMessage> Compete(FixtureUser? target, Guid? version, string username) =>
            target is null
                ? await Post(api, "Create", new
                {
                    Username = username, DisplayName = "Synthetic contender", InitialPassword = RandomPassword()
                }, race.Token)
                : await Post(api, "Update", new { UserId = target.Id, Version = version, Entity = new { Username = username } },
                    race.Token);
    }

    [Fact]
    public async Task ReservedUsernameEquivalentsCannotBeCreatedOrRenamed()
    {
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        var actor = await SeedAdministrator(sql);
        using var api = await Authorize(actor);
        var target = await CreateUser(fixture, "reserve-target", false);
        var version = await Version(api, target.Id);
        foreach (var name in new[] { "Admin", "aDmIn", " \tADMIN\t " })
        {
            using var create = await Post(api, "Create", new
            {
                Username = name, DisplayName = "Synthetic reserved attempt", InitialPassword = RandomPassword()
            }, Cancellation);
            await AssertError(create, HttpStatusCode.Forbidden, "ProtectedAccount", "reserved", "create");
            using var rename = await Post(api, "Update", new { UserId = target.Id, Version = version, Entity = new { Username = name } },
                Cancellation);
            await AssertError(rename, HttpStatusCode.Forbidden, "ProtectedAccount", "reserved", "rename");
        }
        Assert.Equal(version, await Version(api, target.Id));
        Assert.Empty(await ReadAudit(sql, actor.Id));
    }

    [Fact]
    public async Task BusinessReferenceRollsBackAllDeleteEffectsAndSuccessfulDeleteRevokesExistingBearer()
    {
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        var actor = await SeedAdministrator(sql);
        using var api = await Authorize(actor);
        var target = await CreateUser(fixture, "fk-target", allowRead: true);
        using var caller = await Authorize(target, administration: false);
        await AssertSubject(caller, target.Id);
        try
        {
            await Execute(sql, "SELECT TOP (0) PasswordHash, PasswordSalt INTO #OriginalCredential FROM dbo.Users;");
            await Execute(sql, """
                CREATE TABLE dbo.SyntheticBusinessUserReference (
                    Id int PRIMARY KEY,
                    UserId int NOT NULL REFERENCES dbo.Users(UserId)
                );
                INSERT dbo.SyntheticBusinessUserReference (Id, UserId) VALUES (1, @id);
                INSERT dbo.Roles (RoleName) VALUES ('Synthetic FK role');
                INSERT dbo.UserRoles (UserId, RoleId) VALUES (@id, CONVERT(int, SCOPE_IDENTITY()));
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@id, 'Warehouse:Update', 0);
                INSERT #OriginalCredential SELECT PasswordHash, PasswordSalt FROM dbo.Users WHERE UserId = @id;
                """, new SqlParameter("@id", target.Id));
            var before = await ReadDeleteState(sql, target.Id);
            var version = Assert.IsType<Guid>(before.Version);
            Assert.True(before.CredentialUnchanged);
            Assert.Equal(1, before.MembershipCount);
            Assert.True(before.RoleId > 0);
            Assert.Equal(1, before.GrantCount);
            Assert.Equal(1, before.DenyCount);
            Assert.Equal(1, before.ReferenceCount);
            Assert.Equal(1, before.ActiveFamilies);
            Assert.Equal(0, before.CleanupCount);
            Assert.Equal(0, before.DeleteAuditCount);
            Receipt("delete-fk", "before", before);

            using var blocked = await Post(api, "Delete", new { UserId = target.Id, Version = version }, Cancellation);
            var rolledBack = await ReadDeleteState(sql, target.Id);
            Receipt("delete-fk", "rollback", rolledBack);
            await AssertError(blocked, HttpStatusCode.Conflict, "UserInUse", "delete-fk", "conflict");
            Assert.Equal(before, rolledBack);
            await AssertSubject(caller, target.Id);

            await Execute(sql, "DELETE dbo.SyntheticBusinessUserReference WHERE UserId = @id;", new SqlParameter("@id", target.Id));
            using var deleted = await Post(api, "Delete", new { UserId = target.Id, Version = version }, Cancellation);
            var after = await ReadDeleteState(sql, target.Id);
            Receipt("delete-fk", "committed", after);
            Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
            Assert.Null(after.Version);
            Assert.Null(after.SecurityRevision);
            Assert.False(after.CredentialUnchanged);
            Assert.Equal(0, after.MembershipCount);
            Assert.Null(after.RoleId);
            Assert.Equal(0, after.GrantCount);
            Assert.Equal(0, after.DenyCount);
            Assert.Equal(0, after.ReferenceCount);
            Assert.Equal(before.PermissionGeneration + 2, after.PermissionGeneration);
            Assert.Equal(1, after.DeleteAuditCount);
            Assert.Equal(1, after.CleanupCount);
            Assert.Equal(before.SecurityRevision + 1, after.CleanupRevision);
            using var stale = await caller.GetAsync("/api/v1/me", Cancellation);
            await AssertError(stale, HttpStatusCode.Unauthorized, "NotLoggedIn", "delete-fk", "bearer-after-delete");
            Assert.Contains(stale.Headers.WwwAuthenticate, value => value.Scheme == "Bearer" &&
                value.Parameter?.Contains("invalid_token", StringComparison.Ordinal) == true);
        }
        finally
        {
            using var cleanup = sql.CreateCommand();
            cleanup.CommandText = "DROP TABLE IF EXISTS dbo.SyntheticBusinessUserReference; DROP TABLE IF EXISTS #OriginalCredential;";
            await cleanup.ExecuteNonQueryAsync(CancellationToken.None);
            using var verify = sql.CreateCommand();
            verify.CommandText = "SELECT CASE WHEN OBJECT_ID('dbo.SyntheticBusinessUserReference') IS NULL THEN 1 ELSE 0 END;";
            Assert.Equal(1, await verify.ExecuteScalarAsync(CancellationToken.None));
            Receipt("delete-fk", "cleanup", new { ReferenceTableRemoved = true });
        }
    }

    [Fact]
    public async Task IsActiveAcceptsBooleansAndPreservesOmittedValueButRejectsNullAndNumbers()
    {
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        var actor = await SeedAdministrator(sql);
        using var api = await Authorize(actor);
        var target = await CreateUser(fixture, "is-active-target", false);
        var version = await Version(api, target.Id, expectedActive: true);
        using var deactivate = await Post(api, "Update", new { UserId = target.Id, Version = version, Entity = new { IsActive = false } },
            Cancellation);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        version = await Version(api, target.Id, expectedActive: false);
        using var sparse = await Post(api, "Update", new { UserId = target.Id, Version = version, Entity = new { DisplayName = "Sparse edit" } },
            Cancellation);
        Assert.Equal(HttpStatusCode.OK, sparse.StatusCode);
        version = await Version(api, target.Id, expectedActive: false);
        foreach (var (input, name) in new (object?, string)[] { (null, "null"), (0, "zero"), (1, "one") })
        {
            using var invalid = await Post(api, "Update", new { UserId = target.Id, Version = version, Entity = new { IsActive = input } },
                Cancellation);
            await AssertError(invalid, HttpStatusCode.BadRequest, "InvalidRequest", "is-active", name);
            Assert.Equal(version, await Version(api, target.Id, expectedActive: false));
        }
        using var activate = await Post(api, "Update", new { UserId = target.Id, Version = version, Entity = new { IsActive = true } },
            Cancellation);
        Assert.Equal(HttpStatusCode.OK, activate.StatusCode);
        Assert.NotEqual(version, await Version(api, target.Id, expectedActive: true));
        Assert.Equal(3, (await ReadAudit(sql, actor.Id)).Length);
        Receipt("is-active", "accepted", new { False = false, Omitted = false, True = true });
    }

    private async Task<FixtureUser> SeedAdministrator(SqlConnection sql)
    {
        var actor = await CreateUser(fixture, "integrity-admin", false);
        await Execute(sql, """
            INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
            VALUES (@id, 'Administration:Security', 1), (@id, 'Administration:Credentials', 1),
                (@id, 'Warehouse:Read', 1), (@id, 'Warehouse:Update', 1);
            """, new SqlParameter("@id", actor.Id));
        return actor;
    }

    private async Task<HttpClient> Authorize(FixtureUser user, bool administration = true)
    {
        var request = administration ? AuthorizationRequest.Create(scope: "administration.read administration.write")
            : AuthorizationRequest.Create(clientId: ProofAuthentication.DotNetProbeClientId,
                redirectUri: ProofAuthentication.DotNetProbeRedirectUri, scope: "warehouse.read offline_access");
        using var browser = fixture.CreateClient();
        var code = await GrantCode(browser, user, request);
        using var exchange = administration ? await ExchangeCode(browser, code, request.Verifier)
            : await ExchangeCode(browser, code, request.Verifier, ProofAuthentication.DotNetProbeClientId,
                ProofAuthentication.DotNetProbeRedirectUri);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var issued = await ReadJson(exchange);
        var api = fixture.CreateClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            issued.RootElement.GetProperty("access_token").GetString());
        return api;
    }

    private static async Task AssertSubject(HttpClient client, int id)
    {
        using var response = await client.GetAsync("/api/v1/me", Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var me = await ReadJson(response);
        Assert.Equal(id.ToString(CultureInfo.InvariantCulture), me.RootElement.GetProperty("Subject").GetString());
    }

    private static async Task<Guid> Version(HttpClient api, int id, bool? expectedActive = null)
    {
        using var response = await Post(api, "Retrieve", new { UserId = id }, Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = await ReadJson(response);
        var entity = json.RootElement.GetProperty("Entity");
        if (expectedActive.HasValue)
            Assert.Equal(expectedActive.Value, entity.GetProperty("IsActive").GetBoolean());
        return entity.GetProperty("Version").GetGuid();
    }

    private static async Task<HttpResponseMessage> Post(HttpClient api, string action, object body, CancellationToken token)
    {
        using var content = JsonContent.Create(body, options: JsonSerializerOptions.Default);
        return await api.PostAsync(UserPath + action, content, token);
    }

    private async Task AssertError(HttpResponseMessage response, HttpStatusCode status, string code, string test, string stage)
    {
        using var body = await ReadJson(response);
        Receipt(test, stage, Result(response, body));
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, ErrorCode(body));
    }

    private static object Result(HttpResponseMessage response, JsonDocument body) => new
    {
        Status = (int)response.StatusCode, Code = ErrorCode(body)
    };

    private static string? ErrorCode(JsonDocument body) =>
        body.RootElement.TryGetProperty("Error", out var error) && error.ValueKind == JsonValueKind.Object
            ? error.GetProperty("Code").GetString() : null;

    private void Receipt(string test, string stage, object data) =>
        output.WriteLine(JsonSerializer.Serialize(new { Proof = test, Stage = stage, Data = data }));

    private static string RandomPassword() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    private static async Task WaitForBothSqlWriters(SqlConnection sql, SqlTransaction blocker, CancellationToken cancellation)
    {
        using var observed = sql.CreateCommand();
        observed.Transaction = blocker;
        observed.CommandText = """
            SELECT COUNT(DISTINCT waiter.request_session_id)
            FROM sys.dm_tran_locks AS fixture
            JOIN sys.dm_tran_locks AS waiter
                ON waiter.resource_database_id = fixture.resource_database_id
                AND waiter.resource_description = fixture.resource_description
            WHERE fixture.request_session_id = @@SPID
                AND fixture.resource_database_id = DB_ID()
                AND fixture.resource_type = 'APPLICATION'
                AND fixture.request_status = 'GRANT'
                AND waiter.resource_type = 'APPLICATION'
                AND waiter.request_status = 'WAIT';
            """;
        using var poll = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        do
        {
            if (Equals(2, await observed.ExecuteScalarAsync(cancellation)))
                return;
        }
        while (await poll.WaitForNextTickAsync(cancellation));
    }

    private static Task<CandidateState[]> ReadCandidates(SqlConnection sql, string key, int? firstId, int? secondId) =>
        ReadSqlJson<CandidateState[]>(sql, """
            SELECT UserId, Username, NormalizedUsername, Version,
                CONVERT(bit, CASE WHEN LEN(PasswordHash) > 0 THEN 1 ELSE 0 END) AS CredentialPresent
            FROM dbo.Users WHERE NormalizedUsername = @key OR UserId IN (@firstId, @secondId)
            ORDER BY UserId
            FOR JSON PATH;
            """, new SqlParameter("@key", key), new SqlParameter("@firstId", SqlDbType.Int) { Value = (object?)firstId ?? DBNull.Value },
            new SqlParameter("@secondId", SqlDbType.Int) { Value = (object?)secondId ?? DBNull.Value });

    private static Task<AuditState[]> ReadAudit(SqlConnection sql, int actorId) =>
        ReadSqlJson<AuditState[]>(sql, """
            SELECT TargetId, Operation FROM dbo.AdministrationAudit WHERE ActorUserId = @id ORDER BY AuditId FOR JSON PATH;
            """, new SqlParameter("@id", actorId));

    private static Task<DeleteState> ReadDeleteState(SqlConnection sql, int id) =>
        ReadSqlJson<DeleteState>(sql, """
            SELECT (SELECT Version FROM dbo.Users WHERE UserId = @id) AS Version,
                (SELECT SecurityRevision FROM dbo.Users WHERE UserId = @id) AS SecurityRevision,
                CONVERT(bit, CASE WHEN EXISTS (SELECT 1 FROM dbo.Users u CROSS JOIN #OriginalCredential c
                    WHERE u.UserId = @id AND CONVERT(varbinary(max), u.PasswordHash) = CONVERT(varbinary(max), c.PasswordHash)
                        AND CONVERT(varbinary(max), u.PasswordSalt) = CONVERT(varbinary(max), c.PasswordSalt))
                    THEN 1 ELSE 0 END) AS CredentialUnchanged,
                (SELECT COUNT(*) FROM dbo.UserRoles WHERE UserId = @id) AS MembershipCount,
                (SELECT MAX(RoleId) FROM dbo.UserRoles WHERE UserId = @id) AS RoleId,
                (SELECT COUNT(*) FROM dbo.UserPermissions WHERE UserId = @id AND PermissionKey = 'Warehouse:Read' AND Granted = 1) AS GrantCount,
                (SELECT COUNT(*) FROM dbo.UserPermissions WHERE UserId = @id AND PermissionKey = 'Warehouse:Update' AND Granted = 0) AS DenyCount,
                (SELECT Generation FROM dbo.PermissionGeneration WHERE Id = 1) AS PermissionGeneration,
                (SELECT COUNT(*) FROM dbo.SyntheticBusinessUserReference WHERE Id = 1 AND UserId = @id) AS ReferenceCount,
                (SELECT COUNT(*) FROM dbo.AdministrationAudit WHERE TargetId = @id AND Operation = 'UserDelete') AS DeleteAuditCount,
                (SELECT COUNT(*) FROM dbo.AccountTokenRevocations WHERE UserId = @id) AS CleanupCount,
                (SELECT MAX(SecurityRevision) FROM dbo.AccountTokenRevocations WHERE UserId = @id) AS CleanupRevision,
                (SELECT COUNT(*) FROM auth.TokenFamilies WHERE Subject = CONVERT(nvarchar(20), @id) AND RevokedAt IS NULL) AS ActiveFamilies
            FOR JSON PATH, WITHOUT_ARRAY_WRAPPER, INCLUDE_NULL_VALUES;
            """, new SqlParameter("@id", id));

    private static async Task<T> ReadSqlJson<T>(SqlConnection sql, string query, params SqlParameter[] parameters)
    {
        using var command = sql.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddRange(parameters);
        return JsonSerializer.Deserialize<T>((string?)await command.ExecuteScalarAsync(Cancellation) ?? "[]")!;
    }

    private static async Task Execute(SqlConnection sql, string query, params SqlParameter[] parameters)
    {
        using var command = sql.CreateCommand();
        command.CommandText = query;
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private sealed record CandidateState(int UserId, string Username, string NormalizedUsername, Guid Version, bool CredentialPresent);
    private sealed record UsernameConstraint(string Collation, bool IsUnique, bool IsDisabled);
    private sealed record AuditState(int TargetId, string Operation);
    private sealed record DeleteState(Guid? Version, long? SecurityRevision, bool CredentialUnchanged, int MembershipCount, int? RoleId,
        int GrantCount, int DenyCount, long PermissionGeneration, int ReferenceCount, int DeleteAuditCount,
        int CleanupCount, long? CleanupRevision, int ActiveFamilies);
}
