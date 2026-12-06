using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    [Fact]
    public async Task ReadinessFailsDuringSecuritySchemaOutageAndRecoversWithoutRestart()
    {
        var reader = await CreateUser("ops-health", allowRead: true);
        using var browser = fixture.CreateClient();
        var accessToken = await GrantAccessToken(browser, reader);
        using var operations = fixture.Host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost"), AllowAutoRedirect = false
        });
        await AssertProbe(operations, "/health/live", HttpStatusCode.OK, "ok");
        await AssertProbe(operations, "/health/ready", HttpStatusCode.OK, "ok");

        await RenameSqlObjectAsync("dbo.Users", "UnavailableOperationsUsers");
        try
        {
            await AssertProbe(operations, "/health/live", HttpStatusCode.OK, "ok");
            await AssertProbe(operations, "/health/ready", HttpStatusCode.ServiceUnavailable, "unavailable");
            using var requestDuringOutage = await List(browser, accessToken);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, requestDuringOutage.StatusCode);
        }
        finally
        {
            await RenameSqlObjectAsync("dbo.UnavailableOperationsUsers", "Users");
        }

        await AssertProbe(operations, "/health/ready", HttpStatusCode.OK, "ok");
        using var recovered = await List(browser, accessToken);
        await AssertWarehouseResult(recovered, reader);

        await SetOperationsSecurityTriggerAsync(enabled: false);
        try
        {
            await AssertProbe(operations, "/health/ready", HttpStatusCode.ServiceUnavailable, "unavailable");
        }
        finally
        {
            await SetOperationsSecurityTriggerAsync(enabled: true);
        }
        await AssertProbe(operations, "/health/ready", HttpStatusCode.OK, "ok");
    }

    [Fact]
    public async Task ReadinessUsesTheRuntimeLoginEffectiveWritePermissions()
    {
        var login = $"SapiReady_{Guid.NewGuid():N}";
        var password = "Aa1!" + RandomProof();
        await using var admin = await OpenSql();
        async Task ExecuteAsync(string sql)
        {
            using var command = admin.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync(Cancellation);
        }

        await ExecuteAsync($"CREATE LOGIN [{login}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF;");
        try
        {
            await ExecuteAsync($"""
                CREATE USER [{login}] FOR LOGIN [{login}];
                GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::auth TO [{login}];
                GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo TO [{login}];
                """);
            var runtime = new SqlConnectionStringBuilder(fixture.ConnectionString)
            {
                IntegratedSecurity = false,
                UserID = login,
                Password = password,
                Pooling = false
            };
            await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Default:ConnectionString"] = runtime.ConnectionString
                })));
            using var client = host.CreateClient();
            await ExecuteAsync($"DENY SELECT ON OBJECT::dbo.AdministrationAudit TO [{login}];");
            await AssertProbe(client, "/health/ready", HttpStatusCode.OK, "ok");
            foreach (var (permission, table) in new[]
            {
                ("INSERT", "auth.OpenIddictTokens"), ("UPDATE", "auth.TokenFamilies"),
                ("INSERT", "dbo.AdministrationAudit"), ("DELETE", "dbo.UserRoles"),
                ("SELECT", "dbo.RolePermissions")
            })
            {
                await ExecuteAsync($"DENY {permission} ON OBJECT::{table} TO [{login}];");
                await AssertProbe(client, "/health/live", HttpStatusCode.OK, "ok");
                await AssertProbe(client, "/health/ready", HttpStatusCode.ServiceUnavailable, "unavailable");
                await ExecuteAsync($"GRANT {permission} ON OBJECT::{table} TO [{login}];");
                await AssertProbe(client, "/health/ready", HttpStatusCode.OK, "ok");
            }
        }
        finally
        {
            using var command = admin.CreateCommand();
            command.CommandText = $"DROP USER IF EXISTS [{login}]; DROP LOGIN [{login}];";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task AuthenticationLogsCorrelateOutageAndRevocationWithoutCredentialValues()
    {
        using var logs = new OperationsLogCapture();
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureLogging(logging =>
            logging.AddProvider(logs)));
        using var browser = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        var reader = await CreateUser("ops-log", allowRead: true);
        var legacyHash = await ReadOperationsPasswordHash(reader.Id);
        var failedPassword = RandomProof();
        var queryMarker = RandomProof();
        var returnUrl = QueryHelpers.AddQueryString(AuthorizePath, "code", queryMarker);
        using var login = await browser.GetAsync(QueryHelpers.AddQueryString(LoginPath, "ReturnUrl", returnUrl), Cancellation);
        var csrf = (await ReadForm(login))[AntiforgeryField];
        using var invalidPassword = await SubmitLogin(browser, reader with { Password = failedPassword }, returnUrl, csrf);
        Assert.Equal(HttpStatusCode.Unauthorized, invalidPassword.StatusCode);

        var authorization = AuthorizationRequest.Create(clientId: WebProbeId, redirectUri: WebProbeCallback,
            scope: OfflineWarehouseRead);
        using var challenge = await browser.GetAsync(authorization.Path, Cancellation);
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        using var loginForm = await browser.GetAsync(challenge.Headers.Location, Cancellation);
        var loginCsrf = (await ReadForm(loginForm))[AntiforgeryField];
        using var authenticated = await SubmitLogin(browser, reader, authorization.Path, loginCsrf);
        Assert.Equal(HttpStatusCode.Redirect, authenticated.StatusCode);
        var sessionCookie = authenticated.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0])
            .Single(value => value.StartsWith(".AspNetAuth=", StringComparison.Ordinal)).Split('=', 2)[1];
        var currentHash = await ReadOperationsPasswordHash(reader.Id);
        using var consent = await browser.GetAsync(authenticated.Headers.Location, Cancellation);
        var consentForm = await ReadForm(consent);
        using var grant = await SubmitConsent(browser, consentForm, consentForm[AntiforgeryField]);
        var code = ReadAuthorizationCode(grant, authorization);
        using var exchange = await ExchangeCode(browser, code, authorization.Verifier, WebProbeId, WebProbeCallback);
        using var issued = await ReadJson(exchange);
        var refreshToken = RequiredToken(issued.RootElement, Parameters.RefreshToken);
        using var refresh = await Refresh(browser, refreshToken, WebProbeId);
        using var rotated = await ReadJson(refresh);
        var rotatedAccessToken = RequiredToken(rotated.RootElement, Parameters.AccessToken);
        var rotatedRefreshToken = RequiredToken(rotated.RootElement, Parameters.RefreshToken);

        await RenameSqlObjectAsync("dbo.Users", "UnavailableOperationsLogUsers");
        string traceId;
        try
        {
            using var unavailable = await List(browser, rotatedAccessToken);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            using var error = await ReadJson(unavailable);
            traceId = error.RootElement.GetProperty("Error").GetProperty("ErrorId").GetString()!;
        }
        finally
        {
            await RenameSqlObjectAsync("dbo.UnavailableOperationsLogUsers", "Users");
        }

        using var replay = await Refresh(browser, refreshToken, WebProbeId);
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        using var revoked = await List(browser, rotatedAccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);

        var entries = logs.Entries.ToArray();
        foreach (var secret in new[] { reader.Password, failedPassword, csrf, loginCsrf, queryMarker, code,
            authorization.Verifier, refreshToken, rotatedRefreshToken, rotatedAccessToken, sessionCookie, legacyHash, currentHash })
            Assert.True(entries.All(entry => !entry.Contains(secret, StringComparison.Ordinal)),
                "The captured logging provider received a synthetic credential.");
        Assert.True(entries.Any(entry => entry.Contains(traceId) && entry.Contains("Security authority")),
            "Expected a safely correlated security authority warning.");
        Assert.True(entries.Any(entry => entry.Contains("Account/Login returned 401 for request")),
            "Expected a safely correlated invalid login result.");
        Assert.True(entries.Any(entry => entry.Contains("Account/Login returned 302 for request")),
            "Expected a safely correlated successful login result.");
        Assert.True(entries.Any(entry => entry.Contains("RefreshRotated") && entry.Contains("committed")),
            "Expected the refresh commit outcome.");
        Assert.True(entries.Any(entry => entry.Contains("RefreshReuseRevoked") && entry.Contains("committed")),
            "Expected the revocation commit outcome.");
    }

    private async Task<string> ReadOperationsPasswordHash(int userId)
    {
        await using var connection = await OpenSql();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT PasswordHash FROM dbo.Users WHERE UserId = @userId;";
        command.Parameters.AddWithValue("@userId", userId);
        var value = await command.ExecuteScalarAsync(Cancellation) as string;
        Assert.True(!string.IsNullOrEmpty(value), "Expected the synthetic account to have a stored password hash.");
        return value;
    }

    private async Task SetOperationsSecurityTriggerAsync(bool enabled)
    {
        await using var connection = await OpenSql();
        using var command = connection.CreateCommand();
        command.CommandText = enabled ? "ENABLE TRIGGER dbo.Users_QueueTokenRevocation ON dbo.Users;" :
            "DISABLE TRIGGER dbo.Users_QueueTokenRevocation ON dbo.Users;";
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private static async Task AssertProbe(HttpClient client, string path, HttpStatusCode status, string value)
    {
        using var response = await client.GetAsync(path, Cancellation);
        Assert.Equal(status, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var body = await ReadJson(response);
        var property = Assert.Single(body.RootElement.EnumerateObject());
        Assert.Equal("Status", property.Name);
        Assert.Equal(value, property.Value.GetString());
    }

    private sealed class OperationsLogCapture : ILoggerProvider, ILogger
    {
        internal ConcurrentQueue<string> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue(formatter(state, exception) + exception?.ToString());
    }
}
