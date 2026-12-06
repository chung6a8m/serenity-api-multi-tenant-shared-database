using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using SerenityApi.AppServices;
using SerenityApi.Authentication;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class RefreshLifecycleTests
{
    private const string SessionsPath = "/api/v1/sessions";
    private const string PasswordPath = "/Account/ChangePassword";
    private const string LogoutPath = "/Account/Logout";
    private const string CsrfField = "__RequestVerificationToken";

    [Fact]
    public async Task OwnedFamilyRevocationCommitsOnceAndDoesNotDiscloseOrRevokeOtherUsersFamilies()
    {
        fixture.Clock.Reset();
        var owner = await CreateUser(fixture, "family-owner", allowRead: true);
        var other = await CreateUser(fixture, "family-other", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var current = await SignInBrowser(browser, api, owner);
        var target = await SignIn(owner);
        var foreign = await SignIn(other);

        using var cookieOnly = await browser.GetAsync(SessionsPath, Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, cookieOnly.StatusCode);
        var sessions = await ReadSessions(api, current.AccessToken);
        Assert.Equal(2, sessions.Length);
        var currentId = Assert.Single(sessions, session => session.IsCurrent).Id;
        var targetId = Assert.Single(sessions, session => !session.IsCurrent).Id;
        Assert.Equal(targetId, Assert.Single(await ReadSessions(api, target.AccessToken), session => session.IsCurrent).Id);
        var foreignId = Assert.Single(await ReadSessions(api, foreign.AccessToken)).Id;
        Assert.DoesNotContain(sessions, session => session.Id == foreignId);

        using var foreignTarget = await RevokeFamily(api, current.AccessToken, foreignId);
        using var unknownTarget = await RevokeFamily(api, current.AccessToken, Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, foreignTarget.StatusCode);
        Assert.Equal(foreignTarget.StatusCode, unknownTarget.StatusCode);
        Assert.Equal(await foreignTarget.Content.ReadAsStringAsync(Cancellation),
            await unknownTarget.Content.ReadAsStringAsync(Cancellation));

        using var revoked = await RevokeFamily(api, current.AccessToken, targetId);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        Assert.True(revoked.Headers.CacheControl?.NoStore);
        var committedAt = (await ReadFamilyCleanup(targetId)).RevokedAt;
        Assert.NotNull(committedAt);

        fixture.Clock.Advance(TimeSpan.FromSeconds(1));
        using var repeated = await RevokeFamily(api, current.AccessToken, targetId);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(committedAt, (await ReadFamilyCleanup(targetId)).RevokedAt);
        Assert.Equal(currentId, Assert.Single(await ReadSessions(api, current.AccessToken)).Id);
        await AssertRevoked(api, target);
        await AssertApiStatus(api, current.AccessToken, HttpStatusCode.OK);
        await AssertApiStatus(api, foreign.AccessToken, HttpStatusCode.OK);
        await Rotate(api, current.RefreshToken);
        await Rotate(api, foreign.RefreshToken);

        var replacement = NewPassword();
        await using (var scope = fixture.Host.Services.CreateAsyncScope())
            Assert.True(scope.ServiceProvider.GetRequiredService<UserCredentials>().SetPassword(owner.Id, replacement));
        var renewed = await SignInBrowser(browser, api, owner with { Password = replacement });
        using var laterRepeat = await RevokeFamily(api, renewed.AccessToken, targetId);
        Assert.Equal(HttpStatusCode.OK, laterRepeat.StatusCode);
        Assert.Equal(committedAt, (await ReadFamilyCleanup(targetId)).RevokedAt);
        await AssertApiStatus(api, renewed.AccessToken, HttpStatusCode.OK);
    }

    [Fact]
    public async Task RevokingFamilyRequiresFreshCredentialsForItsBrowserAndClient()
    {
        fixture.Clock.Reset();
        var owner = await CreateUser(fixture, "family-browser", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var target = await SignInBrowser(browser, api, owner);
        var targetId = Assert.Single(await ReadSessions(api, target.AccessToken)).Id;

        var secondClient = AuthorizationRequest.Create(clientId: ProofAuthentication.DotNetProbeClientId,
            redirectUri: ProofAuthentication.DotNetProbeRedirectUri, scope: "warehouse.read offline_access");
        var secondClientCode = await ConsentForExistingLogin(browser, secondClient);
        using var secondExchange = await ExchangeCode(api, secondClientCode, secondClient.Verifier,
            ProofAuthentication.DotNetProbeClientId, ProofAuthentication.DotNetProbeRedirectUri);
        var otherClientTokens = await ReadTokenPair(secondExchange);

        var pendingRequest = NewBrowserRequest();
        var pendingCode = await ConsentForExistingLogin(browser, pendingRequest);
        using var revoked = await RevokeFamily(api, target.AccessToken, targetId);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);

        using var staleCode = await ExchangeCode(api, pendingCode, pendingRequest.Verifier, ClientId, Callback);
        await AssertGrantError(staleCode);
        await GetLoginUrl(browser, NewBrowserRequest());
        await AssertRevoked(api, target);

        await AssertApiStatus(api, otherClientTokens.AccessToken, HttpStatusCode.OK);
        var anotherRequest = AuthorizationRequest.Create(clientId: ProofAuthentication.DotNetProbeClientId,
            redirectUri: ProofAuthentication.DotNetProbeRedirectUri, scope: "warehouse.read offline_access");
        var anotherCode = await ConsentForExistingLogin(browser, anotherRequest);
        using var anotherExchange = await ExchangeCode(api, anotherCode, anotherRequest.Verifier,
            ProofAuthentication.DotNetProbeClientId, ProofAuthentication.DotNetProbeRedirectUri);
        var otherClientFamily = await ReadTokenPair(anotherExchange);
        await AssertApiStatus(api, otherClientFamily.AccessToken, HttpStatusCode.OK);

        var fresh = await SignInBrowser(browser, api, owner);
        await AssertApiStatus(api, fresh.AccessToken, HttpStatusCode.OK);
    }

    [Fact]
    public async Task StaleInFlightRevokeAllDoesNotRevokeFamiliesOfANewerAccountRevision()
    {
        fixture.Clock.Reset();
        var owner = await CreateUser(fixture, "revoke-all-account-race", allowRead: true);
        var barrier = new RevokeAllBarrier();
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<MvcOptions>(options => options.Filters.Add(barrier))));
        using var originalBrowser = CreateBrowser(host);
        using var newBrowser = CreateBrowser(host);
        using var api = CreateBrowser(host);
        var original = await SignInBrowser(originalBrowser, api, owner);
        var pending = SendSessionRequest(api, HttpMethod.Post, "/revoke-all", original.AccessToken, JsonContent.Create(new { }));
        TokenPair renewed;
        long recordedRevision;
        try
        {
            await barrier.Arrived.Task.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
            var replacement = NewPassword();
            await using (var scope = fixture.Host.Services.CreateAsyncScope())
                Assert.True(scope.ServiceProvider.GetRequiredService<UserCredentials>().SetPassword(owner.Id, replacement));
            recordedRevision = await ReadAccountRevision(owner);
            renewed = await SignInBrowser(newBrowser, api, owner with { Password = replacement });
        }
        finally
        {
            barrier.Release.TrySetResult();
        }

        using var rejected = await pending;
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        var challenge = Assert.Single(rejected.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
        Assert.Contains("error=\"invalid_token\"", challenge.Parameter);
        Assert.Equal(recordedRevision, await ReadAccountRevision(owner));
        await AssertApiStatus(api, renewed.AccessToken, HttpStatusCode.OK);
        await Rotate(api, renewed.RefreshToken);
    }

    [Fact]
    public async Task SessionCommandsRejectMalformedOrUnknownJsonAndUnsupportedCharset()
    {
        fixture.Clock.Reset();
        var owner = await CreateUser(fixture, "session-invalid-json", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var pair = await SignInBrowser(browser, api, owner);
        var session = Assert.Single(await ReadSessions(api, pair.AccessToken));
        var invalid = new (string Path, string Body, string Charset)[]
        {
            ("/revoke", "{", "utf-8"),
            ("/revoke", $$"""{"SessionId":"{{session.Id:D}}","Unknown":true}""", "utf-8"),
            ("/revoke", $$"""{"SessionId":"{{session.Id:D}}"}""", "unknown-character-set"),
            ("/revoke-all", "{", "utf-8"),
            ("/revoke-all", """{"Unknown":true}""", "utf-8"),
            ("/revoke-all", "{}", "unknown-character-set")
        };
        foreach (var (path, body, charset) in invalid)
        {
            var content = new StringContent(body, Encoding.UTF8);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = charset };
            using var response = await SendSessionRequest(api, HttpMethod.Post, path, pair.AccessToken, content);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        await AssertApiStatus(api, pair.AccessToken, HttpStatusCode.OK);
    }

    [Fact]
    public async Task SessionListPreflightAllowsTheRegisteredWebOriginWithoutCredentials()
    {
        using var client = fixture.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, SessionsPath);
        request.Headers.Add("Origin", "http://127.0.0.1:4173");
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "Authorization");
        using var response = await client.SendAsync(request, Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("http://127.0.0.1:4173", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("GET", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Methods")).Split(','));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Fact]
    public async Task RevokeAllIncludesCallingFamilyAndDeniesBothStaleBrowserCookies()
    {
        fixture.Clock.Reset();
        var owner = await CreateUser(fixture, "family-revoke-all", allowRead: true);
        using var firstBrowser = fixture.CreateClient();
        using var secondBrowser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var first = await SignInBrowser(firstBrowser, api, owner);
        var second = await SignInBrowser(secondBrowser, api, owner);
        var priorRevision = await ReadAccountRevision(owner);
        using var passwordPage = await firstBrowser.GetAsync(PasswordPath, Cancellation);
        var passwordForm = await ReadForm(passwordPage);

        using var revoked = await SendSessionRequest(api, HttpMethod.Post, "/revoke-all", first.AccessToken,
            JsonContent.Create(new { }));
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        Assert.True(revoked.Headers.CacheControl?.NoStore);
        Assert.True(await ReadAccountRevision(owner) > priorRevision);

        await AssertRevoked(api, first);
        await AssertRevoked(api, second);
        await AssertCookieRevoked(firstBrowser);
        await AssertCookieRevoked(secondBrowser);
        using var rejectedChange = await ChangePassword(firstBrowser, owner.Password, NewPassword(), passwordForm[CsrfField]);
        Assert.Equal(HttpStatusCode.Forbidden, rejectedChange.StatusCode);
        var fresh = await SignInBrowser(firstBrowser, api, owner);
        await AssertApiStatus(api, fresh.AccessToken, HttpStatusCode.OK);
    }

    [Fact]
    public async Task BrowserLogoutRevokesFamiliesFromThatLoginAndPreservesAnotherLogin()
    {
        fixture.Clock.Reset();
        var owner = await CreateUser(fixture, "family-logout", allowRead: true);
        using var browser = fixture.CreateClient();
        using var anotherBrowser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var firstRequest = NewBrowserRequest();
        using var login = await SubmitBrowserLogin(browser, owner, firstRequest);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.True(login.Headers.TryGetValues("Set-Cookie", out var setCookies));
        var issuedCookie = setCookies.Select(header => header.Split(';', 2)[0])
            .FirstOrDefault(cookie => cookie.StartsWith(".AspNetAuth=", StringComparison.Ordinal));
        Assert.True(issuedCookie is not null, "Expected an authentication cookie from interactive sign-in.");
        using var retainedCookie = fixture.Host.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = browser.BaseAddress!,
            HandleCookies = false
        });
        retainedCookie.DefaultRequestHeaders.Add("Cookie", issuedCookie);
        using var validCookie = await retainedCookie.GetAsync(PasswordPath, Cancellation);
        Assert.Equal(HttpStatusCode.OK, validCookie.StatusCode);

        var firstCode = await ConsentForExistingLogin(browser, firstRequest);
        using var firstExchange = await ExchangeCode(api, firstCode, firstRequest.Verifier, ClientId, Callback);
        var first = await ReadTokenPair(firstExchange);
        var nextRequest = NewBrowserRequest();
        var nextCode = await ConsentForExistingLogin(browser, nextRequest);
        using var exchange = await ExchangeCode(api, nextCode, nextRequest.Verifier, ClientId, Callback);
        var second = await ReadTokenPair(exchange);
        var anotherLogin = await SignInBrowser(anotherBrowser, api, owner);

        using var unsigned = await SubmitForm(browser, LogoutPath, new Dictionary<string, string>());
        Assert.Equal(HttpStatusCode.BadRequest, unsigned.StatusCode);
        await AssertApiStatus(api, first.AccessToken, HttpStatusCode.OK);
        using var confirmation = await browser.GetAsync(LogoutPath, Cancellation);
        var form = await ReadForm(confirmation);
        await AssertApiStatus(api, second.AccessToken, HttpStatusCode.OK);

        using var signedOut = await SubmitForm(browser, LogoutPath, form);
        Assert.Equal(HttpStatusCode.Redirect, signedOut.StatusCode);
        Assert.Equal("/Account/Login", signedOut.Headers.Location?.OriginalString);
        await AssertRevoked(api, first);
        await AssertRevoked(api, second);
        await GetLoginUrl(browser, NewBrowserRequest());
        await AssertCookieRevoked(retainedCookie);
        await AssertApiStatus(api, anotherLogin.AccessToken, HttpStatusCode.OK);
        await Rotate(api, anotherLogin.RefreshToken);
        using var otherPasswordPage = await anotherBrowser.GetAsync(PasswordPath, Cancellation);
        Assert.Equal(HttpStatusCode.OK, otherPasswordPage.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PasswordChangeOrTrustedResetRejectsPreviouslyIssuedCredentials(bool trustedReset)
    {
        fixture.Clock.Reset();
        var owner = await CreateUser(fixture, "credential-revision", allowRead: true);
        using var browser = fixture.CreateClient();
        using var olderBrowser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var pair = await SignInBrowser(olderBrowser, api, owner);
        var requestBeforeChange = NewBrowserRequest();
        var codeBeforeChange = await ConsentForExistingLogin(olderBrowser, requestBeforeChange);
        await SignInBrowser(browser, api, owner);
        var revisionBeforeChange = await ReadAccountRevision(owner);
        var replacement = NewPassword();

        if (trustedReset)
        {
            await using var scope = fixture.Host.Services.CreateAsyncScope();
            Assert.True(scope.ServiceProvider.GetRequiredService<UserCredentials>().SetPassword(owner.Id, replacement));
        }
        else
        {
            using var changePage = await browser.GetAsync(PasswordPath, Cancellation);
            var form = await ReadForm(changePage);
            using var changed = await ChangePassword(browser, owner.Password, replacement, form[CsrfField]);
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        }

        Assert.True(await ReadAccountRevision(owner) > revisionBeforeChange);
        await AssertRevoked(api, pair);
        await AssertCookieRevoked(olderBrowser);
        using var oldCode = await ExchangeCode(api, codeBeforeChange, requestBeforeChange.Verifier, ClientId, Callback);
        await AssertGrantError(oldCode);
        await AssertPasswordRejected(owner);
        using var freshBrowser = fixture.CreateClient();
        var fresh = await SignInBrowser(freshBrowser, api, owner with { Password = replacement });
        await AssertApiStatus(api, fresh.AccessToken, HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InactiveOrDeletedAccountCannotSignInOrUseIssuedCredentials(bool hardDelete)
    {
        fixture.Clock.Reset();
        var owner = await CreateUser(fixture, "account-removed", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var pair = await SignInBrowser(browser, api, owner);
        await AssertApiStatus(api, pair.AccessToken, HttpStatusCode.OK);
        var priorRevision = await ReadAccountRevision(owner);

        if (hardDelete)
            await ExecuteAccountSql(owner, """
                BEGIN TRANSACTION;
                DELETE dbo.UserPermissions WHERE UserId = @id;
                DELETE dbo.Users WHERE UserId = @id;
                COMMIT;
                """);
        else
            await ExecuteAccountSql(owner, "UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @id");

        await AssertRevoked(api, pair);
        await AssertCookieRevoked(browser);
        await AssertPasswordRejected(owner);

        if (!hardDelete)
        {
            Assert.True(await ReadAccountRevision(owner) > priorRevision);
            await ExecuteAccountSql(owner, "UPDATE dbo.Users SET IsActive = 1 WHERE UserId = @id");
            await AssertRevoked(api, pair);
            await AssertCookieRevoked(browser);
            var fresh = await SignInBrowser(browser, api, owner);
            await AssertApiStatus(api, fresh.AccessToken, HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task DeactivatingWarehouseOwnerRevokesCredentialsAndKeepsWarehousePrivate()
    {
        fixture.Clock.Reset();
        var owner = await CreateUser(fixture, "warehouse-deactivation-owner", allowRead: true);
        var other = await CreateUser(fixture, "warehouse-deactivation-other", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var ownerTokens = await SignInBrowser(browser, api, owner);
        var otherTokens = await SignIn(other);
        var originalRevision = await ReadAccountRevision(owner);
        var warehouseId = Guid.NewGuid();

        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("@warehouseId", warehouseId);
        command.Parameters.AddWithValue("@id", owner.Id);
        command.Parameters.AddWithValue("@code", "OWN-" + warehouseId.ToString("N")[..16]);
        command.CommandText = """
            INSERT INTO dbo.Warehouses (WarehouseId, Code, Name, ReadOwnerUserId)
            VALUES (@warehouseId, @code, 'Private warehouse deactivation fixture', @id);
            """;
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Cancellation));

        try
        {
            Assert.Equal((owner.Id, 1, 0), await ReadOwnerStateAsync());
            await AssertRetrieveStatusAsync(ownerTokens.AccessToken, HttpStatusCode.OK);
            await AssertRetrieveStatusAsync(otherTokens.AccessToken, HttpStatusCode.NotFound);

            var blocked = await Assert.ThrowsAsync<SqlException>(() => ExecuteAccountSql(owner, """
                SET XACT_ABORT ON;
                BEGIN TRANSACTION;
                DELETE dbo.UserPermissions WHERE UserId = @id;
                DELETE dbo.Users WHERE UserId = @id;
                COMMIT;
                """));
            Assert.Equal(547, blocked.Number);
            Assert.Contains("FK_Warehouses_ReadOwnerUserId_Users", blocked.Message, StringComparison.Ordinal);
            Assert.Equal(originalRevision, await ReadAccountRevision(owner));
            Assert.Equal((owner.Id, 1, 0), await ReadOwnerStateAsync());
            await AssertRetrieveStatusAsync(ownerTokens.AccessToken, HttpStatusCode.OK);

            await ExecuteAccountSql(owner, "UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @id");
            Assert.Equal(originalRevision + 1, await ReadAccountRevision(owner));
            Assert.Equal((owner.Id, 1, 1), await ReadOwnerStateAsync());
            await AssertRevoked(api, ownerTokens);
            await AssertCookieRevoked(browser);
            await AssertPasswordRejected(owner);
            await AssertRetrieveStatusAsync(otherTokens.AccessToken, HttpStatusCode.NotFound);
        }
        finally
        {
            command.CommandText = "DELETE FROM dbo.Warehouses WHERE WarehouseId = @warehouseId";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        async Task<(int Owner, int ReadGrants, int RevocationWork)> ReadOwnerStateAsync()
        {
            command.CommandText = """
                SELECT ReadOwnerUserId,
                    (SELECT COUNT(*) FROM dbo.UserPermissions WHERE UserId = @id AND PermissionKey = 'Warehouse:Read' AND Granted = 1),
                    (SELECT COUNT(*) FROM dbo.AccountTokenRevocations WHERE UserId = @id)
                FROM dbo.Warehouses WHERE WarehouseId = @warehouseId;
                """;
            await using var result = await command.ExecuteReaderAsync(Cancellation);
            Assert.True(await result.ReadAsync(Cancellation));
            return (result.GetInt32(0), result.GetInt32(1), result.GetInt32(2));
        }

        async Task AssertRetrieveStatusAsync(string token, HttpStatusCode expected)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/Warehouse/Retrieve")
            {
                Content = JsonContent.Create(new { EntityId = warehouseId })
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await api.SendAsync(request, Cancellation);
            Assert.Equal(expected, response.StatusCode);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefreshOverlappingAnAccountChangeNeverProducesUsableCredentials(bool issuanceCommitsFirst)
    {
        fixture.Clock.Reset();
        var owner = await CreateUser(fixture, "refresh-account-race", allowRead: true);
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pauseAt = issuanceCommitsFirst
            ? OpenIddictServerHandlers.AttachSignInParameters.Descriptor.Order - 499
            : OpenIddictServerHandlers.RedeemTokenEntry.Descriptor.Order - 501;
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddOpenIddict().AddServer(server => server.AddEventHandler<OpenIddictServerEvents.ProcessSignInContext>(
                handler => handler.SetOrder(pauseAt).UseInlineHandler(async context =>
                {
                    if (context.Request?.IsRefreshTokenGrantType() is not true)
                        return;

                    arrived.TrySetResult();
                    await release.Task.WaitAsync(context.CancellationToken);
                })))));
        using var browser = CreateBrowser(host);
        using var api = CreateBrowser(host);
        var original = await SignInBrowser(browser, api, owner);
        var initial = await ReadFamily(owner);
        var priorRevision = await ReadAccountRevision(owner);
        var replacement = NewPassword();
        var rotation = Refresh(api, original.RefreshToken);
        try
        {
            await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
            var observed = await ReadFamily(owner);
            Assert.Equal(issuanceCommitsFirst ? initial.RefreshGeneration + 1 : initial.RefreshGeneration,
                observed.RefreshGeneration);

            await using var scope = fixture.Host.Services.CreateAsyncScope();
            Assert.True(scope.ServiceProvider.GetRequiredService<UserCredentials>().SetPassword(owner.Id, replacement));
            Assert.True(await ReadAccountRevision(owner) > priorRevision);
        }
        finally
        {
            release.TrySetResult();
        }

        using var response = await rotation;
        if (!issuanceCommitsFirst && response.StatusCode == HttpStatusCode.BadRequest)
            await AssertGrantError(response);
        else
            await AssertRevoked(api, await ReadTokenPair(response));

        await AssertApiStatus(api, original.AccessToken, HttpStatusCode.Unauthorized);
        await AssertCookieRevoked(browser);
        var fresh = await SignInBrowser(browser, api, owner with { Password = replacement });
        await AssertApiStatus(api, fresh.AccessToken, HttpStatusCode.OK);
    }

    [Fact]
    public async Task AccountRevocationSurvivesFailedSqlCleanupAndRetriesOnlyOlderFamiliesAfterRestart()
    {
        fixture.Clock.Reset();
        var owner = await CreateUser(fixture, "account-cleanup", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var original = await SignInBrowser(browser, api, owner);
        var originalFamily = await ReadFamily(owner);
        var subject = owner.Id.ToString(CultureInfo.InvariantCulture);
        await ExecuteSql($"""
            ALTER TABLE auth.TokenFamilies ADD CONSTRAINT CK_Test_RejectAccountHandoff
                CHECK (Subject <> N'{subject}' OR RevokedAt IS NULL);
            ALTER TABLE auth.OpenIddictAuthorizations ADD CONSTRAINT CK_Test_RejectAccountGrantCleanup
                CHECK (Subject <> N'{subject}' OR Status <> N'revoked');
            ALTER TABLE auth.OpenIddictTokens ADD CONSTRAINT CK_Test_RejectAccountTokenCleanup
                CHECK (Subject <> N'{subject}' OR Status <> N'revoked');
            """);
        TokenPair fresh;
        AccountTokenRevocation work;
        try
        {
            var previousRevision = await ReadAccountRevision(owner);
            var replacement = NewPassword();
            await using (var scope = fixture.Host.Services.CreateAsyncScope())
                Assert.True(scope.ServiceProvider.GetRequiredService<UserCredentials>().SetPassword(owner.Id, replacement));
            var nextRevision = await ReadAccountRevision(owner);
            Assert.True(nextRevision > previousRevision);
            work = new AccountTokenRevocation(owner.Id, nextRevision);

            await using (var scope = fixture.Host.Services.CreateAsyncScope())
            {
                var cleanup = scope.ServiceProvider.GetRequiredService<AccountTokenCleanup>();
                var failure = await Assert.ThrowsAsync<SqlException>(() => cleanup.RunAsync(work, Cancellation));
                Assert.Equal(547, failure.Number);
            }
            var pending = await ReadAccountWork(work);
            Assert.True(pending.Attempts > 0);
            Assert.Null(pending.CompletedAt);
            Assert.Null((await ReadFamilyCleanup(originalFamily.Id)).RevokedAt);
            Assert.Equal(new ProtocolState(1, 0, 1, 1, 1), await ReadProtocolState(owner));
            await AssertRevoked(api, original);
            await AssertCookieRevoked(browser);

            await fixture.RestartAsync(Cancellation);
            using var restartedApi = fixture.CreateClient();
            using var restartedBrowser = fixture.CreateClient();
            await AssertRevoked(restartedApi, original);
            var persisted = await ReadAccountWork(work);
            Assert.True(persisted.Attempts >= pending.Attempts);
            Assert.Null(persisted.CompletedAt);
            fresh = await SignInBrowser(restartedBrowser, restartedApi, owner with { Password = replacement });

            await ExecuteSql("ALTER TABLE auth.TokenFamilies DROP CONSTRAINT CK_Test_RejectAccountHandoff;");
            await using (var scope = fixture.Host.Services.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<AccountTokenCleanup>().RunAsync(work, Cancellation);
            var handedOff = await ReadAccountWork(work);
            Assert.True(handedOff.Attempts > pending.Attempts);
            Assert.NotNull(handedOff.CompletedAt);

            await RunFamilyCleanup(originalFamily.Id);
            var failedFamily = await ReadFamilyCleanup(originalFamily.Id);
            Assert.NotNull(failedFamily.RevokedAt);
            Assert.True(failedFamily.Attempts > 0);
            Assert.Null(failedFamily.CompletedAt);
            await AssertRevoked(restartedApi, original);
            await AssertApiStatus(restartedApi, fresh.AccessToken, HttpStatusCode.OK);
        }
        finally
        {
            await ExecuteSql("""
                ALTER TABLE auth.TokenFamilies DROP CONSTRAINT IF EXISTS CK_Test_RejectAccountHandoff;
                ALTER TABLE auth.OpenIddictAuthorizations DROP CONSTRAINT CK_Test_RejectAccountGrantCleanup;
                ALTER TABLE auth.OpenIddictTokens DROP CONSTRAINT CK_Test_RejectAccountTokenCleanup;
                """);
        }

        await RunFamilyCleanup(originalFamily.Id);
        var finished = await ReadFamilyCleanup(originalFamily.Id);
        Assert.NotNull(finished.CompletedAt);
        await RunFamilyCleanup(originalFamily.Id);
        Assert.Equal(finished, await ReadFamilyCleanup(originalFamily.Id));
        Assert.Equal(new ProtocolState(2, 0, 1, 1, 1), await ReadProtocolState(owner));
        using var recoveredApi = fixture.CreateClient();
        await AssertRevoked(recoveredApi, original);
        await AssertApiStatus(recoveredApi, fresh.AccessToken, HttpStatusCode.OK);
        await Rotate(recoveredApi, fresh.RefreshToken);
    }

    private static async Task<TokenPair> SignInBrowser(HttpClient browser, HttpClient api, FixtureUser user,
        AuthorizationRequest? request = null)
    {
        request ??= NewBrowserRequest();
        var code = await GrantCode(browser, user, request);
        using var exchange = await ExchangeCode(api, code, request.Verifier, ClientId, Callback);
        return await ReadTokenPair(exchange);
    }

    private static HttpClient CreateBrowser(WebApplicationFactory<Program> host) =>
        host.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

    private static async Task<string> ConsentForExistingLogin(HttpClient browser, AuthorizationRequest request)
    {
        using var page = await browser.GetAsync(request.Path, Cancellation);
        var form = await ReadForm(page);
        using var consent = await SubmitConsent(browser, form, form[CsrfField]);
        return ReadAuthorizationCode(consent, request);
    }

    private static async Task<ListedSession[]> ReadSessions(HttpClient api, string accessToken)
    {
        using var response = await SendSessionRequest(api, HttpMethod.Get, "", accessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var body = await ReadJson(response);
        return body.RootElement.GetProperty("Entities").EnumerateArray()
            .Select(session => new ListedSession(session.GetProperty("SessionId").GetGuid(),
                session.GetProperty("IsCurrent").GetBoolean())).ToArray();
    }

    private static Task<HttpResponseMessage> RevokeFamily(HttpClient client, string accessToken, Guid sessionId) =>
        SendSessionRequest(client, HttpMethod.Post, "/revoke", accessToken,
            JsonContent.Create(new { SessionId = sessionId }, options: JsonSerializerOptions.Default));

    private static async Task<HttpResponseMessage> SendSessionRequest(HttpClient client, HttpMethod method, string action,
        string accessToken, HttpContent? content = null)
    {
        using var request = new HttpRequestMessage(method, SessionsPath + action) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await client.SendAsync(request, Cancellation);
    }

    private static async Task AssertRevoked(HttpClient api, TokenPair tokens)
    {
        await AssertApiStatus(api, tokens.AccessToken, HttpStatusCode.Unauthorized);
        await AssertRefreshRejected(api, tokens.RefreshToken);
    }

    private static async Task AssertCookieRevoked(HttpClient browser)
    {
        await GetLoginUrl(browser, NewBrowserRequest());
        using var change = await browser.GetAsync(PasswordPath, Cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, change.StatusCode);
    }

    private async Task AssertPasswordRejected(FixtureUser user)
    {
        using var browser = fixture.CreateClient();
        using var login = await SubmitBrowserLogin(browser, user, NewBrowserRequest());
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    private static async Task<HttpResponseMessage> SubmitBrowserLogin(HttpClient browser, FixtureUser user,
        AuthorizationRequest request)
    {
        var loginUrl = await GetLoginUrl(browser, request);
        using var loginPage = await browser.GetAsync(loginUrl, Cancellation);
        var form = await ReadForm(loginPage);
        form.Add("Username", user.Username);
        form.Add("Password", user.Password);
        return await SubmitForm(browser, "/Account/Login", form);
    }

    private static string NewPassword() => Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

    private static Task<HttpResponseMessage> ChangePassword(HttpClient browser, string previous, string replacement,
        string csrf) => SubmitForm(browser, PasswordPath, new Dictionary<string, string>
        {
            [CsrfField] = csrf,
            ["CurrentPassword"] = previous,
            ["NewPassword"] = replacement,
            ["ConfirmPassword"] = replacement
        });

    private static async Task<HttpResponseMessage> SubmitForm(HttpClient browser, string path,
        IReadOnlyDictionary<string, string> fields)
    {
        using var content = new FormUrlEncodedContent(fields);
        return await browser.PostAsync(path, content, Cancellation);
    }

    private async Task<long> ReadAccountRevision(FixtureUser user)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT SecurityRevision FROM dbo.Users WHERE UserId = @id";
        command.Parameters.AddWithValue("@id", user.Id);
        return Assert.IsType<long>(await command.ExecuteScalarAsync(Cancellation));
    }

    private async Task<(int Attempts, DateTimeOffset? CompletedAt)> ReadAccountWork(AccountTokenRevocation work)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Attempts, CompletedAt FROM dbo.AccountTokenRevocations
            WHERE UserId = @id AND SecurityRevision = @revision
            """;
        command.Parameters.AddWithValue("@id", work.UserId);
        command.Parameters.AddWithValue("@revision", work.SecurityRevision);
        await using var rows = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await rows.ReadAsync(Cancellation));
        return (rows.GetInt32(0), rows.IsDBNull(1) ? null : rows.GetDateTimeOffset(1));
    }

    private async Task<(DateTimeOffset? RevokedAt, int Attempts, DateTimeOffset? CompletedAt)> ReadFamilyCleanup(Guid familyId)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT RevokedAt, CleanupAttempts, CleanupCompletedAt FROM auth.TokenFamilies WHERE Id = @id";
        command.Parameters.AddWithValue("@id", familyId);
        await using var rows = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await rows.ReadAsync(Cancellation));
        return (rows.IsDBNull(0) ? null : rows.GetDateTimeOffset(0), rows.GetInt32(1),
            rows.IsDBNull(2) ? null : rows.GetDateTimeOffset(2));
    }

    private async Task RunFamilyCleanup(Guid familyId)
    {
        await using var scope = fixture.Host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TokenFamilyCleanup>().RunAsync(familyId, Cancellation);
    }

    private async Task ExecuteAccountSql(FixtureUser user, string sql)
    {
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@id", user.Id);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private sealed record ListedSession(Guid Id, bool IsCurrent);

    private sealed class RevokeAllBarrier : IAsyncActionFilter
    {
        public TaskCompletionSource Arrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            if (context.HttpContext.Request.Path.Equals(SessionsPath + "/revoke-all", StringComparison.OrdinalIgnoreCase))
            {
                Arrived.TrySetResult();
                await Release.Task.WaitAsync(context.HttpContext.RequestAborted);
            }

            await next();
        }
    }
}
