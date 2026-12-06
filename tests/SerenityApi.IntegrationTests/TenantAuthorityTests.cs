using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using SerenityApi.Authentication;
using SerenityApi.Initialization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed partial class TenantAuthorityTests(TenantProofFixture fixture) : IClassFixture<TenantProofFixture>
{
    private const string TenantClient = "mtsd-tenant-proof";
    private const string Path = "/api/v2/tenant-context";
    private const string Header = "X-Tenant-Id";
    private const string Csrf = "__RequestVerificationToken";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ContextEndpointIsOptInAndRequiresBearer()
    {
        await using var disabled = fixture.Host.WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:EnableTenantProof", "false"));
        using var legacy = disabled.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        using var absent = await legacy.GetAsync(Path, Cancellation);
        Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);

        var ordinaryRoutes = Routes(disabled.Services);
        Assert.Equal(new[] { "GET /api/v2/me", "GET /api/v2/tenant-context", "GET /openapi/api-v2.json",
            "POST /api/v2/Administration/Membership/List", "POST /api/v2/Administration/Membership/SetActive",
            "POST /api/v2/Administration/Membership/SetPermissions", "POST /api/v2/Administration/Membership/SetRoles",
            "POST /api/v2/Administration/Role/Create", "POST /api/v2/Administration/Role/List",
            "POST /api/v2/Administration/Role/Lookup", "POST /api/v2/Administration/Role/Reference",
            "POST /api/v2/Administration/Role/SetPermissions", "POST /api/v2/Warehouse/List",
            "POST /api/v2/Warehouse/Lookup", "POST /api/v2/Warehouse/Retrieve" },
            Routes(fixture.Host.Services).Except(ordinaryRoutes).Order(StringComparer.Ordinal));
        Assert.Empty(ordinaryRoutes.Except(Routes(fixture.Host.Services)));
        using var client = fixture.CreateClient();
        using var anonymous = await client.GetAsync(Path, Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.True(anonymous.Headers.CacheControl?.NoStore);
        await using var production = fixture.Host.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        var rejectedProfile = Assert.Throws<InvalidOperationException>(() => production.CreateClient());
        Assert.Equal("Tenant proof requires the isolated Development proof profile.", rejectedProfile.Message);
        foreach (var closed in new[] { "/Services/Administration/User/List", "/DynamicData/UserData",
            "/DynJS.axd/Lookup.Warehouse-Warehouse.js", "/File/Upload", "/Administration/User", "/api/v1/Warehouse/Export" })
        {
            using var get = await client.GetAsync(closed, Cancellation);
            using var post = await client.PostAsync(closed, null, Cancellation);
            Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        }
    }

    [Fact]
    public async Task PkceBindsTenantThroughRefreshTenantSwitchAndRestart()
    {
        var (a, b, aOnly, bOnly, both) = await Seed();
        using var browserA = fixture.CreateClient();
        using var browserB = fixture.CreateClient();
        using var browserBoth = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var aToken = await Issue(browserA, aOnly, a);
        var bToken = await Issue(browserB, bOnly, b);
        await AssertContext(api, aToken.Access, a, aOnly.Id, a.ToString("D"));
        await AssertContext(api, bToken.Access, b, bOnly.Id);
        using (var cookie = await browserA.GetAsync(Path, Cancellation))
            Assert.Equal(HttpStatusCode.Unauthorized, cookie.StatusCode);
        await AssertDenied(api, aToken.Access, b.ToString("D"));
        await AssertDenied(api, aToken.Access, "invalid");
        await AssertDenied(api, aToken.Access, new[] { a.ToString("D"), b.ToString("D") });
        await AssertDenied(api, Corrupt(aToken.Access));
        await AssertConsentDenied(browserA, Request(b), "access_denied");
        await AssertConsentDenied(browserB, Request(a), "access_denied");
        await AssertConsentDenied(browserA, Request(null), "invalid_request");

        var bothA = await Issue(browserBoth, both, a);
        var bRequest = Request(b);
        var bCode = await Consent(browserBoth, bRequest);
        using var bExchange = await ExchangeCode(browserBoth, bCode, bRequest.Verifier, TenantClient);
        var bothB = await ReadPair(bExchange);
        await AssertContext(api, bothA.Access, a, both.Id);
        await AssertContext(api, bothB.Access, b, both.Id);
        await AssertRefreshRejected(api, bothA.Refresh, "invalid_request", b);
        using var refreshedA = await Refresh(api, bothA.Refresh);
        var rotatedA = await ReadPair(refreshedA);
        await AssertContext(api, rotatedA.Access, a, both.Id);
        await AssertDenied(api, rotatedA.Access, b.ToString("D"));

        using var legacy = fixture.CreateClient();
        var v1 = await GrantAccessToken(legacy, both);
        await AssertDenied(api, v1);
        using (var sessionRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/sessions"))
        {
            sessionRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", v1);
            using var sessions = await api.SendAsync(sessionRequest, Cancellation);
            Assert.Equal(HttpStatusCode.OK, sessions.StatusCode);
            using var json = await ReadJson(sessions);
            var entity = Assert.Single(json.RootElement.GetProperty("Entities").EnumerateArray());
            Assert.Equal("sapi-proof", entity.GetProperty("ClientId").GetString());
        }
        await using (var sql = new SqlConnection(fixture.ConnectionString))
        {
            await sql.OpenAsync(Cancellation);
            using var lookup = sql.CreateCommand();
            lookup.CommandText = "SELECT Id FROM auth.TokenFamilies WHERE TenantId = @tenant AND Subject = @subject;";
            lookup.Parameters.AddWithValue("@tenant", a);
            lookup.Parameters.AddWithValue("@subject", both.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var proofFamily = Assert.IsType<Guid>(await lookup.ExecuteScalarAsync(Cancellation));
            using var revoke = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions/revoke")
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", v1) },
                Content = JsonContent.Create(new { SessionId = proofFamily }, options: JsonSerializerOptions.Default)
            };
            using var rejected = await api.SendAsync(revoke, Cancellation);
            Assert.Equal(HttpStatusCode.NotFound, rejected.StatusCode);
        }
        foreach (var path in new[] { "/api/v1/me", "/api/v1/Warehouse/List", "/api/v1/Administration/Role/List" })
        {
            using var request = new HttpRequestMessage(path.EndsWith("/List", StringComparison.Ordinal) ? HttpMethod.Post : HttpMethod.Get, path)
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", rotatedA.Access) }
            };
            using var rejected = await api.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        }

        await fixture.RestartAsync(Cancellation);
        using var restarted = fixture.CreateClient();
        await AssertContext(restarted, rotatedA.Access, a, both.Id);
        using var refreshedB = await Refresh(restarted, bothB.Refresh);
        var rotatedB = await ReadPair(refreshedB);
        await AssertContext(restarted, rotatedB.Access, b, both.Id);
        await AssertDenied(restarted, rotatedB.Access, a.ToString("D"));
        TestContext.Current.TestOutputHelper?.WriteLine("A-only/B-only/A+B: tenant binding, v1 rejection, attempted refresh switching and restart verified.");
    }

    [Fact]
    public async Task CurrentAuthorityIsCheckedAtConsentExchangeAccessAndRefresh()
    {
        var (a, b, aOnly, bOnly, both) = await Seed();
        using var browser = fixture.CreateClient();
        using var unaffected = fixture.CreateClient();
        var original = await Issue(browser, aOnly, a);
        var control = await Issue(unaffected, bOnly, b);
        var pending = Request(a);
        var pendingCode = await Consent(browser, pending);
        using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        var beforeDelete = await RecordAuthorityAsync(sql, "regrant-before-delete", a, aOnly.Id);

        await Sql(sql, """
            DELETE dbo.TenantMemberships WHERE TenantId = @tenant AND UserId = @user;
            """, new("@tenant", a), new("@user", aOnly.Id));
        var afterDelete = await RecordAuthorityAsync(sql, "regrant-after-delete", a, aOnly.Id);
        Assert.Null(afterDelete.Stamp);
        await AssertDenied(browser, original.Access);
        await AssertRefreshRejected(browser, original.Refresh, "invalid_grant");
        using var deniedCode = await ExchangeCode(browser, pendingCode, pending.Verifier, TenantClient);
        await AssertProtocolError(deniedCode, "invalid_grant");
        await RecordHttpAsync("deleted-membership-code-exchange", deniedCode);
        await AssertConsentDenied(browser, Request(a), "access_denied");
        await AssertContext(unaffected, control.Access, b, bOnly.Id);

        await Sql(sql, """
            INSERT dbo.TenantMemberships (TenantId, UserId, IsActive) VALUES (@tenant, @user, 1);
            """, new("@tenant", a), new("@user", aOnly.Id));
        var afterInsert = await RecordAuthorityAsync(sql, "regrant-after-insert", a, aOnly.Id);
        Assert.NotNull(afterInsert.Stamp);
        Assert.NotEqual(beforeDelete.Stamp, afterInsert.Stamp);
        Assert.Equal(beforeDelete.Generation, afterInsert.Generation);
        using (var oldAccess = await GetContext(browser, original.Access, assertion: null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, oldAccess.StatusCode);
            await RecordHttpAsync("regrant-old-access", oldAccess);
        }
        using (var oldRefresh = await Refresh(browser, original.Refresh))
        {
            await AssertProtocolError(oldRefresh, "invalid_grant");
            await RecordHttpAsync("regrant-old-refresh", oldRefresh);
        }
        var regranted = Request(a);
        var code = await Consent(browser, regranted);
        using var exchanged = await ExchangeCode(browser, code, regranted.Verifier, TenantClient);
        var regrantedToken = await ReadPair(exchanged);
        using (var currentAccess = await GetContext(browser, regrantedToken.Access, assertion: null))
        {
            Assert.Equal(HttpStatusCode.OK, currentAccess.StatusCode);
            var body = await RecordHttpAsync("regrant-new-access", currentAccess);
            Assert.Equal(a, body.GetProperty("TenantId").GetGuid());
            Assert.Equal(aOnly.Id, body.GetProperty("UserId").GetInt32());
        }

        await Sql(sql, "UPDATE dbo.TenantMemberships SET IsActive = 0 WHERE TenantId = @tenant AND UserId = @user;",
            new("@tenant", a), new("@user", aOnly.Id));
        await AssertDenied(browser, regrantedToken.Access);
        await Sql(sql, "UPDATE dbo.TenantMemberships SET IsActive = 1 WHERE TenantId = @tenant AND UserId = @user;",
            new("@tenant", a), new("@user", aOnly.Id));
        await AssertDenied(browser, regrantedToken.Access);
        await AssertRefreshRejected(browser, regrantedToken.Refresh, "invalid_grant");

        using var dualBrowser = fixture.CreateClient();
        var dual = await Issue(dualBrowser, both, a);
        var proof = Request(a);
        using var consentPage = await dualBrowser.GetAsync(proof.Path, Cancellation);
        var form = await ReadForm(consentPage);
        form["tenant_id"] = b.ToString("D");
        using var changedConsent = await SubmitConsent(dualBrowser, form, form[Csrf]);
        AssertCallbackError(changedConsent, proof, "access_denied");

        await Sql(sql, """
            UPDATE dbo.Tenants SET IsActive = 0 WHERE TenantId = @tenant;
            """, new SqlParameter("@tenant", a));
        await AssertDenied(dualBrowser, dual.Access);
        await AssertRefreshRejected(dualBrowser, dual.Refresh, "invalid_grant");
        await AssertContext(unaffected, control.Access, b, bOnly.Id);
        await Sql(sql, "UPDATE dbo.Tenants SET IsActive = 1 WHERE TenantId = @tenant;", new SqlParameter("@tenant", a));
        await AssertDenied(dualBrowser, dual.Access);
        await AssertRefreshRejected(dualBrowser, dual.Refresh, "invalid_grant");
        TestContext.Current.TestOutputHelper?.WriteLine("Removed/regranted membership, pending code, altered consent and inactive/reactivated tenant verified.");
    }

    [Fact]
    public async Task MembershipRevocationWinsAgainstAnOverlappingRefresh()
    {
        var (a, _, user, _, _) = await Seed();
        using var browser = fixture.CreateClient();
        var original = await Issue(browser, user, a);
        await using var observer = new SqlConnection(fixture.ConnectionString);
        await using var writer = new SqlConnection(fixture.ConnectionString);
        await observer.OpenAsync(Cancellation);
        await writer.OpenAsync(Cancellation);
        var beforeRevoke = await RecordAuthorityAsync(observer, "lock-before-revoke", a, user.Id);
        await using var transaction = (SqlTransaction)await writer.BeginTransactionAsync(Cancellation);
        using var update = writer.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = """
            UPDATE dbo.TenantMemberships SET IsActive = 0
            WHERE TenantId = @tenant AND UserId = @user;
            """;
        update.Parameters.AddWithValue("@tenant", a);
        update.Parameters.AddWithValue("@user", user.Id);
        Assert.Equal(1, await update.ExecuteNonQueryAsync(Cancellation));

        var refresh = Refresh(browser, original.Refresh);
        using var probe = observer.CreateCommand();
        probe.CommandText = """
            SELECT CONVERT(int, r.session_id), CONVERT(int, r.blocking_session_id), r.wait_type, r.wait_time
            FROM sys.dm_exec_requests r CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) t
            WHERE r.database_id = DB_ID() AND r.blocking_session_id = @writer
                AND r.wait_type LIKE 'LCK[_]M[_]%' AND t.text LIKE '%m.MembershipStamp%';
            """;
        probe.Parameters.AddWithValue("@writer", writer.ServerProcessId);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        using var poll = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        do
        {
            Assert.False(refresh.IsCompleted);
            await using var blocked = await probe.ExecuteReaderAsync(timeout.Token);
            if (await blocked.ReadAsync(timeout.Token))
            {
                Assert.Equal(writer.ServerProcessId, blocked.GetInt32(1));
                RecordReceipt("lock-refresh-wait", "sql-dmv", new
                {
                    WaitingSpid = blocked.GetInt32(0), BlockingSpid = blocked.GetInt32(1),
                    WaitType = blocked.GetString(2), WaitMilliseconds = blocked.GetInt32(3)
                });
                Assert.False(await blocked.ReadAsync(timeout.Token));
                break;
            }
        }
        while (await poll.WaitForNextTickAsync(timeout.Token));
        await transaction.CommitAsync(Cancellation);

        using var response = await refresh;
        await AssertProtocolError(response, "invalid_grant");
        await RecordHttpAsync("lock-after-commit-refresh", response);
        await AssertDenied(browser, original.Access);
        var afterRevoke = await RecordAuthorityAsync(observer, "lock-after-revoke", a, user.Id);
        Assert.Equal(0L, beforeRevoke.Generation);
        Assert.Equal(beforeRevoke.Generation, afterRevoke.Generation);
        Assert.Equal(beforeRevoke.Revision + 1, afterRevoke.Revision);
        Assert.Equal(beforeRevoke.Stamp, afterRevoke.Stamp);
        TestContext.Current.TestOutputHelper?.WriteLine("SQL observed refresh waiting on the membership writer. Committed revocation rejected refresh and left generation at 0.");
    }

    [Fact]
    public async Task UpgradePreservesLegacyFamiliesAndStampsExistingMembership()
    {
        await using var upgrade = new PreTenantAuthorityFixture();
        await upgrade.InitializeAsync();
        using var client = upgrade.CreateClient();
        using var before = await client.GetAsync("/health/ready", Cancellation);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, before.StatusCode);
        await RecordHttpAsync("upgrade-before-readiness", before);
        await using var connection = new SqlConnection(upgrade.ConnectionString);
        await connection.OpenAsync(Cancellation);
        var tenant = Guid.NewGuid();
        var family = Guid.NewGuid();
        await Sql(connection, """
            DECLARE @org uniqueidentifier = NEWID();
            INSERT dbo.Organizations (OrganizationId, Code, Name) VALUES (@org, N'PRE', N'Before');
            INSERT dbo.Tenants (TenantId, OrganizationId, Code, Name) VALUES (@tenant, @org, N'PRE', N'Before');
            INSERT dbo.TenantMemberships (TenantId, UserId) VALUES (@tenant, 1);
            INSERT auth.TokenFamilies (Id, Subject, SecurityRevision, ClientId, AuthorizationId,
                CreatedAt, AbsoluteExpiresAt, IdleExpiresAt, RefreshGeneration, CleanupAttempts)
            VALUES (@family, N'1', 0, N'legacy', N'synthetic', SYSUTCDATETIME(),
                DATEADD(day, 1, SYSUTCDATETIME()), DATEADD(day, 1, SYSUTCDATETIME()), 7, 0);
            """, new("@tenant", tenant), new("@family", family));
        using (var snapshot = connection.CreateCommand())
        {
            snapshot.CommandText = """
                SELECT (SELECT MAX(Version) FROM dbo.VersionInfo),
                    (SELECT MAX(MigrationId) FROM auth.__EFMigrationsHistory),
                    COL_LENGTH(N'dbo.TenantMemberships', N'MembershipStamp'),
                    COL_LENGTH(N'auth.TokenFamilies', N'TenantId'), f.RefreshGeneration,
                    m.IsActive, m.SecurityRevision
                FROM auth.TokenFamilies f CROSS JOIN dbo.TenantMemberships m
                WHERE f.Id = @family AND m.TenantId = @tenant AND m.UserId = 1;
                """;
            snapshot.Parameters.AddWithValue("@family", family);
            snapshot.Parameters.AddWithValue("@tenant", tenant);
            await using var row = await snapshot.ExecuteReaderAsync(Cancellation);
            Assert.True(await row.ReadAsync(Cancellation));
            Assert.True(row.IsDBNull(2));
            Assert.True(row.IsDBNull(3));
            Assert.Equal(7L, row.GetInt64(4));
            RecordReceipt("upgrade-before", "sql", new
            {
                SqlVersion = connection.ServerVersion, BusinessMigration = row.GetInt64(0), AuthMigration = row.GetString(1),
                MembershipStampColumnPresent = !row.IsDBNull(2), FamilyTenantColumnPresent = !row.IsDBNull(3),
                Generation = row.GetInt64(4), MembershipActive = row.GetBoolean(5), MembershipRevision = row.GetInt64(6)
            });
        }
        BootstrapMigrations.Apply(upgrade.Host.Services);
        await AuthenticationMigration.ApplyAsync(upgrade.Host.Services, Cancellation);
        using var after = await client.GetAsync("/health/ready", Cancellation);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        await RecordHttpAsync("upgrade-after-readiness", after);

        using var probe = connection.CreateCommand();
        probe.CommandText = """
            SELECT m.MembershipStamp, m.IsActive, m.SecurityRevision, f.TenantId, f.TenantAuthorityVersion, f.RefreshGeneration,
                (SELECT MAX(Version) FROM dbo.VersionInfo), (SELECT MAX(MigrationId) FROM auth.__EFMigrationsHistory)
            FROM dbo.TenantMemberships m CROSS JOIN auth.TokenFamilies f
            WHERE m.TenantId = @tenant AND m.UserId = 1 AND f.Id = @family;
            """;
        probe.Parameters.AddWithValue("@tenant", tenant);
        probe.Parameters.AddWithValue("@family", family);
        await using (var row = await probe.ExecuteReaderAsync(Cancellation))
        {
            Assert.True(await row.ReadAsync(Cancellation));
            Assert.NotEqual(Guid.Empty, row.GetGuid(0));
            Assert.False(row.GetBoolean(1));
            Assert.Equal(0L, row.GetInt64(2));
            Assert.True(row.IsDBNull(3));
            Assert.True(row.IsDBNull(4));
            Assert.Equal(7L, row.GetInt64(5));
            RecordReceipt("upgrade-after", "sql", new
            {
                SqlVersion = connection.ServerVersion, MembershipStamp = row.GetGuid(0), MembershipActive = row.GetBoolean(1),
                MembershipRevision = row.GetInt64(2), FamilyTenantIsNull = row.IsDBNull(3), FamilyVersionIsNull = row.IsDBNull(4),
                Generation = row.GetInt64(5), BusinessMigration = row.GetInt64(6), AuthMigration = row.GetString(7)
            });
            Assert.False(await row.ReadAsync(Cancellation));
        }
        probe.CommandText = "UPDATE auth.TokenFamilies SET TenantId = @tenant WHERE Id = @family;";
        var partialBinding = await Assert.ThrowsAsync<SqlException>(() => probe.ExecuteNonQueryAsync(Cancellation));
        Assert.Equal(547, partialBinding.Number);
        RecordReceipt("upgrade-partial-binding", "sql-error", new { SqlError = partialBinding.Number });
        TestContext.Current.TestOutputHelper?.WriteLine("Readiness 503→200, legacy family generation preserved, existing membership stamped, and SQL rejected partial binding.");
    }

    private static string[] Routes(IServiceProvider services) => services.GetRequiredService<EndpointDataSource>().Endpoints
        .OfType<RouteEndpoint>().SelectMany(endpoint =>
            (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => method + " /" + endpoint.RoutePattern.RawText!.TrimStart('/'))).ToArray();

    private async Task<(Guid A, Guid B, FixtureUser AOnly, FixtureUser BOnly, FixtureUser Both)> Seed(TenantProofFixture? target = null)
    {
        target ??= fixture;
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var aOnly = await CreateUser(target, "tenant-a", allowRead: true);
        var bOnly = await CreateUser(target, "tenant-b", allowRead: true);
        var both = await CreateUser(target, "tenant-both", allowRead: true);
        await using var connection = new SqlConnection(target.ConnectionString);
        await connection.OpenAsync(Cancellation);
        await Sql(connection, """
            DECLARE @org uniqueidentifier = NEWID();
            INSERT dbo.Organizations (OrganizationId, Code, Name, IsActive) VALUES (@org, CONVERT(nvarchar(36), @org), N'Fixture', 1);
            INSERT dbo.Tenants (TenantId, OrganizationId, Code, Name, IsActive)
            VALUES (@a, @org, N'A', N'Tenant A', 1), (@b, @org, N'B', N'Tenant B', 1);
            INSERT dbo.TenantMemberships (TenantId, UserId, IsActive)
            VALUES (@a, @aOnly, 1), (@b, @bOnly, 1), (@a, @both, 1), (@b, @both, 1);
            """, new("@a", a), new("@b", b), new("@aOnly", aOnly.Id), new("@bOnly", bOnly.Id), new("@both", both.Id));
        return (a, b, aOnly, bOnly, both);
    }

    private static async Task Sql(SqlConnection connection, string sql, params SqlParameter[] parameters)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private static AuthorizationRequest Request(Guid? tenant)
    {
        var request = AuthorizationRequest.Create(clientId: TenantClient, scope: "tenant.context offline_access");
        return tenant is { } value
            ? request with { Path = QueryHelpers.AddQueryString(request.Path, "tenant_id", value.ToString("D")) }
            : request;
    }

    private static async Task<(string Access, string Refresh)> Issue(HttpClient client, FixtureUser user, Guid tenant)
    {
        var request = Request(tenant);
        var code = await GrantCode(client, user, request);
        using var response = await ExchangeCode(client, code, request.Verifier, TenantClient);
        return await ReadPair(response);
    }

    private static async Task<string> Consent(HttpClient client, AuthorizationRequest request)
    {
        using var page = await client.GetAsync(request.Path, Cancellation);
        var form = await ReadForm(page);
        using var response = await SubmitConsent(client, form, form[Csrf]);
        return ReadAuthorizationCode(response, request);
    }

    private static async Task AssertConsentDenied(HttpClient client, AuthorizationRequest request, string error)
    {
        using var response = await client.GetAsync(request.Path, Cancellation);
        AssertCallbackError(response, request, error);
    }

    private static void AssertCallbackError(HttpResponseMessage response, AuthorizationRequest request, string error)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var callback = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal(request.RedirectUri, callback.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(callback.Query);
        Assert.Equal(error, query["error"].ToString());
        Assert.Equal(request.State, query["state"].ToString());
        Assert.False(query.ContainsKey("code"));
    }

    private static async Task<(string Access, string Refresh)> ReadPair(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        return (body.RootElement.GetProperty("access_token").GetString()!, body.RootElement.GetProperty("refresh_token").GetString()!);
    }

    private static async Task<HttpResponseMessage> Refresh(HttpClient client, string refresh, Guid? overrideTenant = null)
    {
        var fields = new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["client_id"] = TenantClient
        };
        if (overrideTenant is { } tenant)
            fields.Add("tenant_id", tenant.ToString("D"));
        using var content = new FormUrlEncodedContent(fields);
        return await client.PostAsync("/connect/token", content, Cancellation);
    }

    private static async Task AssertRefreshRejected(HttpClient client, string token, string error, Guid? tenant = null)
    {
        using var response = await Refresh(client, token, tenant);
        await AssertProtocolError(response, error);
    }

    private static async Task AssertProtocolError(HttpResponseMessage response, string error)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Equal(error, body.RootElement.GetProperty("error").GetString());
        Assert.False(body.RootElement.TryGetProperty("access_token", out _));
        Assert.False(body.RootElement.TryGetProperty("refresh_token", out _));
    }

    private static async Task AssertContext(HttpClient client, string access, Guid tenant, int user, string? assertion = null)
    {
        using var response = await GetContext(client, access, assertion is null ? null : new[] { assertion });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var body = await ReadJson(response);
        Assert.Equal(tenant, body.RootElement.GetProperty("TenantId").GetGuid());
        Assert.Equal(user, body.RootElement.GetProperty("UserId").GetInt32());
        Assert.Equal(2, body.RootElement.EnumerateObject().Count());
    }

    private static async Task AssertDenied(HttpClient client, string token, string? header = null) =>
        await AssertDenied(client, token, header is null ? null : new[] { header });

    private static async Task AssertDenied(HttpClient client, string token, string[]? header)
    {
        using var response = await GetContext(client, token, header);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.False(body.RootElement.TryGetProperty("TenantId", out _));
    }

    private static async Task<HttpResponseMessage> GetContext(HttpClient client, string access, string[]? assertion)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        if (assertion is not null)
            request.Headers.Add(Header, assertion);
        return await client.SendAsync(request, Cancellation);
    }

    private static string Corrupt(string token)
    {
        var position = token.Length / 2;
        return token[..position] + (token[position] == 'A' ? 'B' : 'A') + token[(position + 1)..];
    }
}

public sealed class TenantProofFixture : AuthenticationFixture
{
    internal bool WarehouseCutover { get; init; }

    protected override void ConfigureHost(IWebHostBuilder builder) =>
        builder.UseSetting("Authentication:EnableTenantProof", "true")
            .UseSetting("Warehouse:EnableTenantCutover", WarehouseCutover ? "true" : "false");
}

internal sealed class PreTenantAuthorityFixture : ApiFixture
{
    protected override bool EnableAuthentication => true;
    protected override long? BusinessMigrationVersion => 20261206130000;

    protected override async Task ApplyAuthenticationMigrationsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await database.Database.GetService<IMigrator>()
            .MigrateAsync("20261205093822_ManagedClientRegistration", cancellationToken);
    }
}
