using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Serenity.Abstractions;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationAuthorityOrderingTests(AdministrationOrderingFixture fixture)
    : IClassFixture<AdministrationOrderingFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("direct security", "User/Update", false)]
    [InlineData("direct security", "User/Update", true)]
    [InlineData("direct credentials", "User/SetPassword", false)]
    [InlineData("direct credentials", "User/SetPassword", true)]
    [InlineData("role security", "UserPermission/Update", false)]
    [InlineData("role security", "UserPermission/Update", true)]
    [InlineData("role credentials", "User/SetPassword", false)]
    [InlineData("role credentials", "User/SetPassword", true)]
    [InlineData("grant authority", "RolePermission/Update", false)]
    [InlineData("grant authority", "RolePermission/Update", true)]
    [InlineData("membership", "UserRole/Update", false)]
    [InlineData("membership", "UserRole/Update", true)]
    [InlineData("account", "RolePermission/Update", false)]
    [InlineData("account", "RolePermission/Update", true)]
    [InlineData("family", "User/Update", false)]
    [InlineData("family", "User/Update", true)]
    public async Task ACommittedAuthorityChangeAndAnAdministrationWriteAreOrdered(
        string change, string operation, bool mutationFirst)
    {
        var actor = await CreateUser(fixture, "order-actor", allowRead: false);
        var target = await CreateUser(fixture, "order-target", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using var command = sql.CreateCommand();
        command.Parameters.AddWithValue("@actor", actor.Id);
        command.Parameters.AddWithValue("@target", target.Id);
        command.Parameters.AddWithValue("@roleName", "Actor " + Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("@targetRoleName", "Target " + Guid.NewGuid().ToString("N"));
        command.CommandText = """
            INSERT dbo.Roles (RoleName) VALUES (@roleName);
            SELECT CONVERT(int, SCOPE_IDENTITY());
            """;
        var role = Assert.IsType<int>(await command.ExecuteScalarAsync(Cancellation));
        command.Parameters.AddWithValue("@role", role);
        command.CommandText = """
            INSERT dbo.Roles (RoleName) VALUES (@targetRoleName);
            SELECT CONVERT(int, SCOPE_IDENTITY());
            """;
        var targetRole = Assert.IsType<int>(await command.ExecuteScalarAsync(Cancellation));
        command.Parameters.AddWithValue("@targetRole", targetRole);
        command.CommandText = """
            INSERT dbo.Roles (RoleName) VALUES (@targetRoleName + N' alternative');
            SELECT CONVERT(int, SCOPE_IDENTITY());
            """;
        var alternativeRole = Assert.IsType<int>(await command.ExecuteScalarAsync(Cancellation));
        command.CommandText = """
            INSERT dbo.UserRoles (UserId, RoleId) VALUES (@actor, @role);
            INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@actor, N'Warehouse:Read', 1);
            """;
        command.CommandText += change is "role security" or "membership"
            ? "INSERT dbo.RolePermissions (RoleId, PermissionKey) VALUES (@role, N'Administration:Security');"
            : "INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@actor, N'Administration:Security', 1);";
        command.CommandText += change is "role credentials"
            ? "INSERT dbo.RolePermissions (RoleId, PermissionKey) VALUES (@role, N'Administration:Credentials');"
            : "INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@actor, N'Administration:Credentials', 1);";
        if (change == "account")
            command.CommandText += "INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@actor, N'Warehouse:Update', 1);";
        await command.ExecuteNonQueryAsync(Cancellation);

        var path = "/api/v1/Administration/" + operation;
        var barrier = new MutationBarrier(path, mutationFirst);
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<MvcOptions>(options => options.Filters.Add(barrier))));
        using var api = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var authorization = AuthorizationRequest.Create(scope: "administration.read administration.write warehouse.read");
        var code = await GrantCode(api, actor with { Username = actor.Username.ToUpperInvariant() }, authorization);
        using var exchange = await ExchangeCode(api, code, authorization.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var tokens = await ReadJson(exchange);
        api.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.RootElement.GetProperty("access_token").GetString());
        using var warmed = await api.GetAsync("/api/v1/me", Cancellation);
        Assert.Equal(HttpStatusCode.OK, warmed.StatusCode);
        using var profile = await ReadJson(warmed);
        Assert.Equal(actor.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            profile.RootElement.GetProperty("Subject").GetString());
        using var canonical = await api.PostAsJsonAsync("/api/v1/Warehouse/List", new { },
            JsonSerializerOptions.Default, Cancellation);
        Assert.Equal(HttpStatusCode.OK, canonical.StatusCode);
        Assert.Equal(actor.Username, Assert.Single(canonical.Headers.GetValues("X-Test-Username")));

        command.Parameters.AddWithValue("@operation", operation.Replace("/", "", StringComparison.Ordinal));
        using (var temp = sql.CreateCommand())
        {
            temp.CommandText = "CREATE TABLE #CredentialBaseline (PasswordHash varbinary(max), PasswordSalt varbinary(max));";
            await temp.ExecuteNonQueryAsync(Cancellation);
        }
        await SaveCredentialBaseline();
        var initial = await ReadSnapshot();
        Assert.False(initial.CredentialChanged);
        await using var authoritySql = new SqlConnection(fixture.ConnectionString);
        await authoritySql.OpenAsync(Cancellation);
        using var authority = PrepareAuthorityChange(authoritySql);
        command.Parameters.AddWithValue("@authoritySession", authoritySql.ServerProcessId);
        var write = Send(initial.Version);
        Task<int>? pendingAuthority = null;
        string? authorityWaitType = null;
        var authorityRows = 0;
        try
        {
            var reached = await Task.WhenAny(barrier.Reached.Task, write).WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
            if (reached == write)
                await FailBeforeCheckpoint(write);
            if (mutationFirst)
            {
                pendingAuthority = authority.ExecuteNonQueryAsync(Cancellation);
                authorityWaitType = await WaitForAuthorityWriter(pendingAuthority);
            }
            else
                authorityRows = await authority.ExecuteNonQueryAsync(Cancellation);
        }
        finally
        {
            barrier.Release.TrySetResult();
        }

        using var response = await write;
        var tokenInvalid = change is "account" or "family";
        var denied = tokenInvalid ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
        var error = tokenInvalid ? "NotLoggedIn" : change == "grant authority" ? "PermissionGrantDenied" : "AccessDenied";
        if (mutationFirst)
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        else
            await AssertDenied(response);

        if (pendingAuthority is not null)
            authorityRows = await pendingAuthority;
        Assert.Equal(1, authorityRows);
        var after = await ReadSnapshot();
        Assert.Equal(initial.AuditCount + (mutationFirst ? 1 : 0), after.AuditCount);
        Assert.Equal(mutationFirst, after.Version != initial.Version);
        Assert.Equal(mutationFirst && operation == "User/SetPassword", after.CredentialChanged);
        Assert.Equal(mutationFirst && operation == "User/Update", after.DisplayName != initial.DisplayName);
        Assert.Equal(mutationFirst && operation == "UserRole/Update" ? $"[{{\"RoleId\":{targetRole}}}]" : "[]",
            after.Memberships);
        Assert.Equal(mutationFirst && operation == "UserPermission/Update"
            ? """[{"PermissionKey":"Warehouse:Read","Granted":true}]""" : "[]", after.DirectGrants);
        Assert.Equal(mutationFirst && operation == "RolePermission/Update"
            ? """[{"PermissionKey":"Warehouse:Read"}]""" : "[]", after.RoleGrants);
        var changesGeneration = operation is "UserRole/Update" or "UserPermission/Update" or "RolePermission/Update";
        Assert.Equal(initial.Generation + (tokenInvalid ? 0 : 1) + (mutationFirst && changesGeneration ? 1 : 0),
            after.Generation);
        if (change == "grant authority")
        {
            using var current = await api.GetAsync("/api/v1/me", Cancellation);
            Assert.Equal(HttpStatusCode.OK, current.StatusCode);
            using var currentProfile = await ReadJson(current);
            Assert.Contains(currentProfile.RootElement.GetProperty("Operations").EnumerateArray(),
                capability => capability.GetString() == "AdminRolePermissionUpdate");
            Assert.DoesNotContain(currentProfile.RootElement.GetProperty("Permissions").EnumerateArray(),
                permission => permission.GetString() == "Warehouse:Read");
        }
        await SaveCredentialBaseline();
        using var subsequent = await Send(after.Version, subsequent: true);
        await AssertDenied(subsequent);
        var final = await ReadSnapshot();
        Assert.Equal(after with { CredentialChanged = false }, final);
        TestContext.Current.TestOutputHelper!.WriteLine(JsonSerializer.Serialize(new
        {
            change, operation, mutationFirst,
            Checkpoint = mutationFirst ? "authority writer waiting on the administration transaction" : "HTTP authorized, handler pending",
            AuthorityWaitType = authorityWaitType,
            AuthorityRowsAffected = authorityRows,
            Sequence = mutationFirst ? "mutation commit, authority commit" : "authority commit, mutation rejected",
            InitialStatus = (int)response.StatusCode, SubsequentStatus = (int)subsequent.StatusCode,
            Error = error, VersionChanged = after.Version != initial.Version,
            after.CredentialChanged, SubsequentCredentialUnchanged = !final.CredentialChanged,
            SubsequentStateUnchanged = true,
            Memberships = JsonSerializer.Deserialize<JsonElement>(after.Memberships),
            DirectGrants = JsonSerializer.Deserialize<JsonElement>(after.DirectGrants),
            RoleGrants = JsonSerializer.Deserialize<JsonElement>(after.RoleGrants),
            InitialAssociations = new
            {
                Memberships = JsonSerializer.Deserialize<JsonElement>(initial.Memberships),
                DirectGrants = JsonSerializer.Deserialize<JsonElement>(initial.DirectGrants),
                RoleGrants = JsonSerializer.Deserialize<JsonElement>(initial.RoleGrants)
            },
            GenerationDelta = after.Generation - initial.Generation, AuditDelta = after.AuditCount - initial.AuditCount
        }));

        async Task<HttpResponseMessage> Send(Guid version, bool subsequent = false)
        {
            object body = operation switch
            {
                "User/Update" => new { UserId = target.Id, Version = version,
                    Entity = new { DisplayName = subsequent ? "Must remain unchanged" : "Changed fixture" } },
                "User/SetPassword" => new { UserId = target.Id, Version = version, NewPassword = "Replacement_" + Guid.NewGuid().ToString("N") },
                "UserPermission/Update" => new { UserId = target.Id, Version = version, Permissions = new[] { new { PermissionKey = "Warehouse:Read", Granted = !subsequent } } },
                "UserRole/Update" => new { UserId = target.Id, Version = version,
                    RoleIds = new[] { subsequent ? alternativeRole : targetRole } },
                "RolePermission/Update" => new { RoleId = targetRole, Version = version,
                    PermissionKeys = RolePermissionKeys(subsequent) },
                _ => throw new ArgumentOutOfRangeException(nameof(operation))
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = JsonContent.Create(body, options: JsonSerializerOptions.Default)
            };
            return await api.SendAsync(request, Cancellation);
        }

        string[] RolePermissionKeys(bool subsequent)
        {
            if (!subsequent)
                return ["Warehouse:Read"];
            if (mutationFirst)
                return [];
            // For a rejected first write, keep trying to add the exact revoked grant.
            return change == "grant authority" ? ["Warehouse:Read"] : ["Warehouse:Update"];
        }

        async Task AssertDenied(HttpResponseMessage message)
        {
            Assert.Equal(denied, message.StatusCode);
            using var json = await ReadJson(message);
            Assert.Equal(error, json.RootElement.GetProperty("Error").GetProperty("Code").GetString());
        }

        SqlCommand PrepareAuthorityChange(SqlConnection connection)
        {
            var request = connection.CreateCommand();
            request.Parameters.AddWithValue("@actor", actor.Id);
            request.Parameters.AddWithValue("@role", role);
            request.Parameters.AddWithValue("@subject", actor.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            request.CommandText = change switch
            {
                "direct security" => "DELETE dbo.UserPermissions WHERE UserId = @actor AND PermissionKey = N'Administration:Security';",
                "direct credentials" => "DELETE dbo.UserPermissions WHERE UserId = @actor AND PermissionKey = N'Administration:Credentials';",
                "role security" => "DELETE dbo.RolePermissions WHERE RoleId = @role AND PermissionKey = N'Administration:Security';",
                "role credentials" => "DELETE dbo.RolePermissions WHERE RoleId = @role AND PermissionKey = N'Administration:Credentials';",
                "grant authority" => "DELETE dbo.UserPermissions WHERE UserId = @actor AND PermissionKey = N'Warehouse:Read';",
                "membership" => "DELETE dbo.UserRoles WHERE UserId = @actor AND RoleId = @role;",
                "account" => "UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @actor;",
                "family" => "UPDATE auth.TokenFamilies SET RevokedAt = SYSUTCDATETIME() WHERE Subject = @subject AND RevokedAt IS NULL;",
                _ => throw new ArgumentOutOfRangeException(nameof(change))
            };
            return request;
        }

        async Task<string> WaitForAuthorityWriter(Task<int> pending)
        {
            command.CommandText = """
                SELECT r.wait_type
                FROM sys.dm_exec_requests r
                WHERE r.session_id = @authoritySession AND r.database_id = DB_ID() AND r.wait_type LIKE N'LCK[_]M[_]%'
                  AND EXISTS (
                      SELECT 1 FROM sys.dm_tran_locks held
                      WHERE held.request_session_id = r.blocking_session_id AND held.resource_database_id = DB_ID()
                        AND held.resource_type = 'APPLICATION' AND held.request_status = 'GRANT'
                        AND held.request_owner_type = 'TRANSACTION' AND held.request_mode = 'X'
                  );
                """;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            using var poll = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
            do
            {
                if (await command.ExecuteScalarAsync(deadline.Token) is string waitType)
                    return waitType;
                if (pending.IsCompleted)
                    Assert.Fail($"Authority writer returned {await pending} affected rows before the administration barrier was released.");
            }
            while (await poll.WaitForNextTickAsync(deadline.Token));
            throw new InvalidOperationException("The authority writer did not reach the expected SQL lock wait.");
        }

        async Task SaveCredentialBaseline()
        {
            command.CommandText = """
                DELETE #CredentialBaseline;
                INSERT #CredentialBaseline
                SELECT CONVERT(varbinary(max), PasswordHash), CONVERT(varbinary(max), PasswordSalt)
                FROM dbo.Users WHERE UserId = @target;
                """;
            await command.ExecuteNonQueryAsync(Cancellation);
        }

        async Task<Snapshot> ReadSnapshot()
        {
            command.CommandText = """
                SELECT CASE WHEN @operation = N'RolePermissionUpdate'
                    THEN (SELECT Version FROM dbo.Roles WHERE RoleId = @targetRole) ELSE Version END,
                    DisplayName, CAST(CASE WHEN EXISTS (
                        SELECT CONVERT(varbinary(max), PasswordHash), DATALENGTH(PasswordHash),
                               CONVERT(varbinary(max), PasswordSalt), DATALENGTH(PasswordSalt)
                        EXCEPT SELECT PasswordHash, DATALENGTH(PasswordHash),
                                      PasswordSalt, DATALENGTH(PasswordSalt) FROM #CredentialBaseline
                    ) THEN 1 ELSE 0 END AS bit),
                    (SELECT Generation FROM dbo.PermissionGeneration WHERE Id = 1),
                    (SELECT COUNT(*) FROM dbo.AdministrationAudit WHERE ActorUserId = @actor AND Operation = @operation),
                    COALESCE((SELECT RoleId FROM dbo.UserRoles WHERE UserId = @target ORDER BY RoleId FOR JSON PATH), N'[]'),
                    COALESCE((SELECT PermissionKey, Granted FROM dbo.UserPermissions WHERE UserId = @target
                        ORDER BY PermissionKey COLLATE Latin1_General_100_BIN2 FOR JSON PATH), N'[]'),
                    COALESCE((SELECT PermissionKey FROM dbo.RolePermissions WHERE RoleId = @targetRole
                        ORDER BY PermissionKey COLLATE Latin1_General_100_BIN2 FOR JSON PATH), N'[]')
                FROM dbo.Users WHERE UserId = @target;
                """;
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            Assert.True(await reader.ReadAsync(Cancellation));
            return new(reader.GetGuid(0), reader.GetString(1), reader.GetBoolean(2), reader.GetInt64(3),
                reader.GetInt32(4), reader.GetString(5), reader.GetString(6), reader.GetString(7));
        }
    }

    [Theory]
    [InlineData("RolePermission/Update", "UserRole/Update", false)]
    [InlineData("RolePermission/Update", "UserRole/Update", true)]
    [InlineData("Role/Update", "UserRole/Update", false)]
    [InlineData("Role/Update", "UserRole/Update", true)]
    [InlineData("Role/Update", "RolePermission/Update", false)]
    [InlineData("Role/Update", "RolePermission/Update", true)]
    public async Task RoleEditorsUseTheCommittedGrantSourcesAndVersions(string firstRoute, string secondRoute, bool reverse)
    {
        var manager = await CreateUser(fixture, "role-manager", allowRead: false);
        var editor = await CreateUser(fixture, "role-editor", allowRead: false);
        var target = await CreateUser(fixture, "role-member", allowRead: false);
        var beforeName = "Basic " + Guid.NewGuid().ToString("N");
        var afterName = "Protected " + Guid.NewGuid().ToString("N");
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using var command = sql.CreateCommand();
        command.Parameters.AddWithValue("@manager", manager.Id);
        var rootName = (firstRoute, secondRoute) switch
        {
            ("RolePermission/Update", _) => "GrantMember",
            (_, "UserRole/Update") => "RenameMember",
            _ => "RenameGrant"
        };
        rootName += reverse ? "Second" : "First";
        command.Parameters.AddWithValue("@rootName", rootName);
        command.Parameters.AddWithValue("@editor", editor.Id);
        command.Parameters.AddWithValue("@target", target.Id);
        command.Parameters.AddWithValue("@name", beforeName);
        command.CommandText = """
            UPDATE dbo.Users SET Username = @rootName, NormalizedUsername = UPPER(@rootName) WHERE UserId = @manager;
            INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
            VALUES (@editor, N'Administration:Security', 1);
            INSERT dbo.Roles (RoleName) VALUES (@name);
            SELECT CONVERT(int, SCOPE_IDENTITY());
            """;
        var roleId = Assert.IsType<int>(await command.ExecuteScalarAsync(Cancellation));
        manager = manager with { Username = rootName };
        command.Parameters.AddWithValue("@role", roleId);
        var before = await ReadRoleState();
        var (first, second) = reverse ? (secondRoute, firstRoute) : (firstRoute, secondRoute);
        var afterFirstHandler = new MutationBarrier(PathFor(first), afterHandler: true);
        var beforeSecondHandler = new MutationBarrier(PathFor(second), afterHandler: false);
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<MvcOptions>(options =>
            {
                options.Filters.Add(afterFirstHandler);
                options.Filters.Add(beforeSecondHandler);
            })));
        host.Services.GetRequiredService<ITwoLevelCache>().Memory.Set("ImplicitPermissions",
            (IDictionary<string, HashSet<string>>)new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Role:" + afterName] = new(StringComparer.OrdinalIgnoreCase) { "Warehouse:Delete" },
                ["Warehouse:Delete"] = new(StringComparer.OrdinalIgnoreCase) { "Warehouse:Create" }
            });
        using var firstApi = await SignIn(first);
        using var secondApi = await SignIn(second);
        var secondWrite = SendRoleEdit(secondApi, second);
        Task<HttpResponseMessage>? initialWrite = null;
        try
        {
            await AwaitCheckpoint(beforeSecondHandler, secondWrite);
            initialWrite = SendRoleEdit(firstApi, first);
            await AwaitCheckpoint(afterFirstHandler, initialWrite);
            command.CommandText = """
                DECLARE @result int;
                EXEC @result = sp_getapplock @Resource = N'SerenityApi.Administration',
                    @LockMode = N'Exclusive', @LockOwner = N'Session', @LockTimeout = 0;
                IF @result >= 0 EXEC sp_releaseapplock @Resource = N'SerenityApi.Administration', @LockOwner = N'Session';
                SELECT @result;
                """;
            Assert.Equal(-1, await command.ExecuteScalarAsync(Cancellation));
            beforeSecondHandler.Release.TrySetResult();
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            command.CommandText = """
                SELECT COUNT(*) FROM sys.dm_tran_locks
                WHERE resource_database_id = DB_ID() AND resource_type = 'APPLICATION' AND request_status = 'WAIT';
                """;
            using var poll = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
            while (!Equals(1, await command.ExecuteScalarAsync(deadline.Token)))
                await poll.WaitForNextTickAsync(deadline.Token);
        }
        finally
        {
            afterFirstHandler.Release.TrySetResult();
            beforeSecondHandler.Release.TrySetResult();
        }
        using var written = await initialWrite!;
        using var competing = await secondWrite;
        Assert.Equal(HttpStatusCode.OK, written.StatusCode);
        var sharedVersion = secondRoute == "RolePermission/Update";
        var expected = sharedVersion ? HttpStatusCode.Conflict : reverse ? HttpStatusCode.OK : HttpStatusCode.Forbidden;
        Assert.Equal(expected, competing.StatusCode);
        string? observedError = null;
        if (expected != HttpStatusCode.OK)
        {
            using var rejected = await ReadJson(competing);
            observedError = rejected.RootElement.GetProperty("Error").GetProperty("Code").GetString();
            Assert.Equal(sharedVersion ? "AdministrationVersionConflict" : "PermissionGrantDenied",
                observedError);
        }
        var after = await ReadRoleState();
        Assert.Equal(!sharedVersion && reverse ? 1 : 0, after.MembershipCount);
        Assert.Equal(firstRoute == "RolePermission/Update" || (sharedVersion && reverse) ? 1 : 0, after.GrantCount);
        Assert.Equal(firstRoute == "Role/Update" && (!sharedVersion || !reverse) ? afterName : beforeName, after.Name);
        Assert.NotEqual(before.RoleVersion, after.RoleVersion);
        Assert.Equal(after.MembershipCount == 1, before.UserVersion != after.UserVersion);
        Assert.Equal(before.AuditCount + 1 + after.MembershipCount, after.AuditCount);
        Assert.Equal(before.Generation + 1 + after.MembershipCount, after.Generation);
        TestContext.Current.TestOutputHelper!.WriteLine(JsonSerializer.Serialize(new
        {
            First = first, Second = second,
            Checkpoint = "first handler returned, second authorized and WAIT on the transaction application lock",
            FirstStatus = (int)written.StatusCode, SecondStatus = (int)competing.StatusCode, SecondError = observedError,
            after.MembershipCount, after.GrantCount, Renamed = after.Name == afterName,
            GenerationDelta = after.Generation - before.Generation, AuditDelta = after.AuditCount - before.AuditCount
        }));

        async Task<HttpClient> SignIn(string route)
        {
            using var browser = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
            var auth = AuthorizationRequest.Create(scope: "administration.read administration.write");
            var code = await GrantCode(browser, route == "UserRole/Update" ? editor : manager, auth);
            using var exchange = await ExchangeCode(browser, code, auth.Verifier);
            Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
            using var token = await ReadJson(exchange);
            var api = host.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
            api.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", token.RootElement.GetProperty("access_token").GetString());
            return api;
        }

        Task<HttpResponseMessage> SendRoleEdit(HttpClient api, string route)
        {
            object body = route switch
            {
                "Role/Update" => new { RoleId = roleId, Version = before.RoleVersion, Entity = new { RoleName = afterName } },
                "RolePermission/Update" => new { RoleId = roleId, Version = before.RoleVersion, PermissionKeys = new[] { "Warehouse:Delete" } },
                _ => new { UserId = target.Id, Version = before.UserVersion, RoleIds = new[] { roleId } }
            };
            return api.PostAsJsonAsync(PathFor(route), body, JsonSerializerOptions.Default, Cancellation);
        }

        static string PathFor(string route) => "/api/v1/Administration/" + route;

        static async Task AwaitCheckpoint(MutationBarrier barrier, Task<HttpResponseMessage> request)
        {
            var done = await Task.WhenAny(barrier.Reached.Task, request).WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
            if (done == request)
                await FailBeforeCheckpoint(request);
        }

        async Task<RoleState> ReadRoleState()
        {
            command.CommandText = """
                SELECT r.RoleName, r.Version, u.Version,
                    (SELECT COUNT(*) FROM dbo.UserRoles WHERE UserId = @target AND RoleId = @role),
                    (SELECT COUNT(*) FROM dbo.RolePermissions WHERE RoleId = @role),
                    (SELECT COUNT(*) FROM dbo.AdministrationAudit WHERE ActorUserId IN (@manager, @editor)),
                    (SELECT Generation FROM dbo.PermissionGeneration WHERE Id = 1)
                FROM dbo.Roles r CROSS JOIN dbo.Users u WHERE r.RoleId = @role AND u.UserId = @target;
                """;
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            Assert.True(await reader.ReadAsync(Cancellation));
            return new(reader.GetString(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetInt32(3),
                reader.GetInt32(4), reader.GetInt32(5), reader.GetInt64(6));
        }
    }

    private static async Task FailBeforeCheckpoint(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        using var json = await ReadJson(response);
        var error = json.RootElement.TryGetProperty("Error", out var body)
            ? body.GetProperty("Code").GetString()
            : null;
        Assert.Fail($"Mutation returned {(int)response.StatusCode} {error} before reaching the checkpoint.");
    }

    private sealed record RoleState(string Name, Guid RoleVersion, Guid UserVersion, int MembershipCount,
        int GrantCount, int AuditCount, long Generation);

    private sealed record Snapshot(Guid Version, string DisplayName, bool CredentialChanged, long Generation,
        int AuditCount, string Memberships, string DirectGrants, string RoleGrants);

    private sealed class MutationBarrier(string path, bool afterHandler) : IAsyncActionFilter, IOrderedFilter
    {
        private int entered;
        public int Order => int.MaxValue;
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            if (!context.HttpContext.Request.Path.Equals(path) || Interlocked.Exchange(ref entered, 1) != 0)
            {
                await next();
                return;
            }
            if (afterHandler)
            {
                var result = await next();
                if (result.Exception is not null || result.Canceled)
                    return;
            }
            Reached.TrySetResult();
            await Release.Task.WaitAsync(context.HttpContext.RequestAborted);
            if (!afterHandler)
                await next();
        }
    }
}

public sealed class AdministrationOrderingFixture : AuthenticationFixture
{
    protected override void ConfigureHost(IWebHostBuilder builder) => builder.UseSetting("PermissionService:SuperAdmins",
        "GrantMemberFirst,GrantMemberSecond,RenameMemberFirst,RenameMemberSecond,RenameGrantFirst,RenameGrantSecond");
}
