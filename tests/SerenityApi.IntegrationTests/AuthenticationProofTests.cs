using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using SerenityApi.Administration;
using OpenIddict.Abstractions;
using SerenityApi.Authentication;
using Xunit;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed partial class AuthenticationProofTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    private const string AuthorizePath = "/connect/authorize";
    private const string TokenPath = "/connect/token";
    private const string LoginPath = "/Account/Login";
    private const string WarehouseList = "/api/v1/Warehouse/List";
    private const string ClientId = "sapi-proof";
    private const string RedirectUri = "https://client.example.test/callback";
    private const string WebProbeId = "sapi-web-probe";
    private const string WebProbeOrigin = "http://127.0.0.1:4173";
    private const string WebProbeCallback = WebProbeOrigin + "/callback";
    private const string DotNetProbeId = "sapi-dotnet-probe";
    private const string DotNetProbeCallback = "http://127.0.0.1:4174/callback";
    private const string AntiforgeryField = "__RequestVerificationToken";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(WebProbeId, WebProbeCallback)]
    [InlineData(DotNetProbeId, DotNetProbeCallback)]
    public async Task RegisteredProbesCanExchangeCodeWithoutClientSecret(string clientId, string callback)
    {
        var reader = await CreateUser("probe", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var request = AuthorizationRequest.Create(clientId: clientId, redirectUri: callback);
        var code = await GrantCode(browser, reader, request);
        using var exchange = await ExchangeCode(api, code, request.Verifier, clientId, callback);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var response = await List(api, await ReadAccessToken(exchange));
        await AssertWarehouseResult(response, reader);
    }

    [Theory]
    [InlineData(WebProbeId, DotNetProbeCallback)]
    [InlineData(DotNetProbeId, WebProbeCallback)]
    [InlineData(DotNetProbeId, "http://127.0.0.1:4175/callback")]
    [InlineData(WebProbeId, WebProbeOrigin + "/other")]
    public async Task AuthorizationDoesNotRedirectToAnUnregisteredCallback(string clientId, string callback)
    {
        using var client = fixture.CreateClient();
        var request = AuthorizationRequest.Create(clientId: clientId, redirectUri: callback);
        using var response = await client.GetAsync(request.Path, Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Location"));
        var body = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.Contains("error:invalid_request", body.Split('\n', StringSplitOptions.TrimEntries));
    }

    [Theory]
    [InlineData(DotNetProbeId, DotNetProbeCallback, false)]
    [InlineData(WebProbeId, WebProbeOrigin + "/other", false)]
    [InlineData(WebProbeId, WebProbeCallback, true)]
    public async Task ProbeExchangeRequiresTheOriginalClientRedirectAndVerifier(string clientId, string callback,
        bool useOtherVerifier)
    {
        var reader = await CreateUser("probe-binding", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var request = AuthorizationRequest.Create(clientId: WebProbeId, redirectUri: WebProbeCallback);
        var code = await GrantCode(browser, reader, request);
        using var response = await ExchangeCode(api, code, useOtherVerifier ? RandomProof() : request.Verifier,
            clientId, callback);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Equal("invalid_grant", body.RootElement.GetProperty("error").GetString());
        Assert.False(body.RootElement.TryGetProperty("access_token", out _));
    }

    [Theory]
    [InlineData(TokenPath, "content-type", WebProbeOrigin, true)]
    [InlineData(TokenPath, "content-type", "http://127.0.0.1:4174", false)]
    [InlineData(WarehouseList, "authorization,content-type", WebProbeOrigin, true)]
    [InlineData(WarehouseList, "authorization,content-type", "https://other.example.test", false)]
    [InlineData("/api/v1/Warehouse/Retrieve", "authorization,content-type", WebProbeOrigin, true)]
    public async Task BrowserProbeCorsAllowsOnlyItsOriginWithoutCredentials(string path, string headers,
        string origin, bool allowed)
    {
        using var client = fixture.CreateClient();
        using var preflight = new HttpRequestMessage(HttpMethod.Options, path);
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", headers);

        using var response = await client.SendAsync(preflight, Cancellation);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
        if (allowed)
        {
            Assert.Equal(origin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
            Assert.Equal("POST", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Methods")));
            var allowedHeaders = Assert.Single(response.Headers.GetValues("Access-Control-Allow-Headers"))
                .Split(',', StringSplitOptions.TrimEntries);
            Assert.Equal(2, allowedHeaders.Length);
            Assert.Contains("Authorization", allowedHeaders, StringComparer.OrdinalIgnoreCase);
            Assert.Contains("Content-Type", allowedHeaders, StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        }
    }

    [Fact]
    public async Task BrowserProbeCanReadBearerChallengeWithoutCookies()
    {
        using var client = fixture.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, WarehouseList)
        {
            Content = JsonContent.Create(new { })
        };
        request.Headers.Add("Origin", WebProbeOrigin);

        using var response = await client.SendAsync(request, Cancellation);
        await AssertBearerChallenge(response);
        Assert.Equal(WebProbeOrigin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        var exposed = Assert.Single(response.Headers.GetValues("Access-Control-Expose-Headers"))
            .Split(',', StringSplitOptions.TrimEntries);
        Assert.Contains("WWW-Authenticate", exposed, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Retry-After", exposed, StringComparer.OrdinalIgnoreCase);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Fact]
    public async Task ProofClientWorksWithoutAdminRoutes()
    {
        var reader = await CreateUser("reader", allowRead: true);
        using var client = fixture.CreateClient();
        foreach (var route in new[]
        {
            "/Administration/User", "/Services/Administration/User/List", "/DynamicData/UserData"
        })
        {
            using var absent = await client.GetAsync(route, Cancellation);
            Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);
        }

        var token = await GrantAccessToken(client, reader);
        using var response = await List(client, token);
        await AssertWarehouseResult(response, reader);
    }

    [Fact]
    public async Task ConsentAllowsOnlyTheRequestedRegisteredCallbackOrigin()
    {
        const string secondClientId = "sapi-proof-second";
        const string secondRedirect = "https://second.example.test:8443/callback";
        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var clients = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        await clients.CreateAsync(new OpenIddictApplicationDescriptor
        {
            ClientId = secondClientId,
            ClientType = OpenIddictConstants.ClientTypes.Public,
            RedirectUris = { new Uri(secondRedirect) },
            Permissions =
            {
                OpenIddictConstants.Permissions.Endpoints.Authorization,
                OpenIddictConstants.Permissions.GrantTypes.AuthorizationCode,
                OpenIddictConstants.Permissions.ResponseTypes.Code,
                OpenIddictConstants.Permissions.Prefixes.Scope + "warehouse.read"
            }
        }, Cancellation);

        var reader = await CreateUser("callback-origin", allowRead: true);
        using var client = fixture.CreateClient();
        var request = AuthorizationRequest.Create(clientId: secondClientId, redirectUri: secondRedirect);
        var loginUrl = await GetLoginUrl(client, request);
        using var loginPage = await client.GetAsync(loginUrl, Cancellation);
        Assert.Contains("form-action 'self';", Assert.Single(loginPage.Headers.GetValues("Content-Security-Policy")));
        var loginForm = await ReadForm(loginPage);
        using var login = await SubmitLogin(client, reader, loginForm["ReturnUrl"], loginForm[AntiforgeryField]);
        AssertLocalRedirect(login, request.Path);

        using var consentPage = await client.GetAsync(request.Path, Cancellation);
        var policy = Assert.Single(consentPage.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("form-action 'self' https://second.example.test:8443;", policy);
        Assert.DoesNotContain("client.example.test", policy);

        var implicitRedirect = AuthorizationRequest.Create(clientId: secondClientId, redirectUri: null);
        using var implicitConsent = await client.GetAsync(implicitRedirect.Path, Cancellation);
        Assert.Equal(policy, Assert.Single(implicitConsent.Headers.GetValues("Content-Security-Policy")));
        Assert.False((await ReadForm(implicitConsent)).ContainsKey("redirect_uri"));

        var consentForm = await ReadForm(consentPage);
        using var consent = await SubmitConsent(client, consentForm, consentForm[AntiforgeryField]);
        Assert.Equal(HttpStatusCode.Redirect, consent.StatusCode);
        var callback = Assert.IsType<Uri>(consent.Headers.Location);
        Assert.Equal(secondRedirect, callback.GetLeftPart(UriPartial.Path));
        Assert.True(QueryHelpers.ParseQuery(callback.Query).ContainsKey("code"));

        var wrongClient = AuthorizationRequest.Create(clientId: secondClientId, redirectUri: RedirectUri);
        using var rejected = await client.GetAsync(wrongClient.Path, Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Null(rejected.Headers.Location);
        Assert.False(rejected.Headers.Contains("Content-Security-Policy"));
    }

    [Fact]
    public async Task ProofRejectsPlaintextBeforeAcceptingOrIssuingCredentials()
    {
        using var client = fixture.CreateClient();
        using var login = await client.GetAsync("http://localhost" + LoginPath, Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, login.StatusCode);
        Assert.False(login.Headers.Contains("Set-Cookie"));
        Assert.Null(login.Headers.Location);
        using var warehouse = await client.PostAsJsonAsync("http://localhost" + WarehouseList, new { }, Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, warehouse.StatusCode);
        Assert.False(warehouse.Headers.Contains("X-Test-User-Id"));
        Assert.Null(warehouse.Headers.Location);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("plain")]
    public async Task AuthorizeRequiresS256Challenge(string? method)
    {
        using var client = fixture.CreateClient();
        var request = AuthorizationRequest.Create(method);
        using var response = await client.GetAsync(request.Path, Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync(Cancellation);
        var lines = body.Split('\n', StringSplitOptions.TrimEntries);
        Assert.Contains("error:invalid_request", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("code:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, "invalid_request")]
    [InlineData(true, "invalid_grant")]
    public async Task TokenExchangeRejectsMissingOrWrongVerifier(bool sendWrongVerifier, string expectedError)
    {
        var reader = await CreateUser("pkce", allowRead: true);
        using var client = fixture.CreateClient();
        var request = AuthorizationRequest.Create();
        var code = await GrantCode(client, reader, request);
        using var response = await ExchangeCode(client, code, sendWrongVerifier ? RandomProof() : null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Equal(expectedError, body.RootElement.GetProperty("error").GetString());
        Assert.False(body.RootElement.TryGetProperty("access_token", out _));
    }

    [Fact]
    public async Task WarehouseRequiresBearerEvenWhenAnotherUserHasAValidCookie()
    {
        var reader = await CreateUser("bearer-reader", allowRead: true);
        var denied = await CreateUser("cookie-denied", allowRead: false);
        using var readerClient = fixture.CreateClient();
        using var deniedClient = fixture.CreateClient();
        using var anonymousClient = fixture.CreateClient();

        var readerToken = await GrantAccessToken(readerClient, reader);
        var deniedToken = await GrantAccessToken(deniedClient, denied);

        using var bearerOnly = await List(anonymousClient, readerToken);
        await AssertWarehouseResult(bearerOnly, reader);

        using var bearerAndCookie = await List(deniedClient, readerToken);
        await AssertWarehouseResult(bearerAndCookie, reader);

        using var deniedBearerAndReaderCookie = await List(readerClient, deniedToken);
        Assert.Equal(HttpStatusCode.Forbidden, deniedBearerAndReaderCookie.StatusCode);
        Assert.True(deniedBearerAndReaderCookie.Headers.CacheControl?.NoStore);
        Assert.False(deniedBearerAndReaderCookie.Headers.Contains("X-Test-User-Id"));
        using var denial = await ReadJson(deniedBearerAndReaderCookie);
        Assert.Equal("AccessDenied", denial.RootElement.GetProperty("Error").GetProperty("Code").GetString());
        Assert.False(denial.RootElement.TryGetProperty("Entities", out _));

        using var cookieOnly = await List(readerClient);
        await AssertBearerChallenge(cookieOnly);
        using var badBearerAndCookie = await List(readerClient, "invalid-access-token");
        await AssertBearerChallenge(badBearerAndCookie);
        using var anonymous = await List(anonymousClient);
        await AssertBearerChallenge(anonymous);
    }

    [Fact]
    public async Task LoginAndConsentRejectMissingAndInvalidAntiforgeryTokens()
    {
        var reader = await CreateUser("csrf", allowRead: true);
        using var client = fixture.CreateClient();
        var request = AuthorizationRequest.Create();

        var loginUrl = await GetLoginUrl(client, request);
        using var loginPage = await client.GetAsync(loginUrl, Cancellation);
        var loginForm = await ReadForm(loginPage);

        foreach (var badToken in new[] { null, "invalid-antiforgery-token" })
        {
            using var rejected = await SubmitLogin(client, reader, request.Path, badToken);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.False(rejected.Headers.Contains("Set-Cookie"));
            await GetLoginUrl(client, request);
        }

        using var login = await SubmitLogin(client, reader, loginForm["ReturnUrl"], loginForm[AntiforgeryField]);
        AssertLocalRedirect(login, request.Path);
        using var consentPage = await client.GetAsync(request.Path, Cancellation);
        var consentForm = await ReadForm(consentPage);

        foreach (var badToken in new[] { null, "invalid-antiforgery-token" })
        {
            using var rejected = await SubmitConsent(client, consentForm, badToken);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Null(rejected.Headers.Location);
        }

        var beforeConsent = await ReadStoreState(reader.Id);
        Assert.Equal(0, beforeConsent.AuthorizationsForUser);
        Assert.Equal(0, beforeConsent.ValidAccessTokensForUser);

        using var consent = await SubmitConsent(client, consentForm, consentForm[AntiforgeryField]);
        using var exchange = await ExchangeCode(client, ReadAuthorizationCode(consent, request), request.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var response = await List(client, await ReadAccessToken(exchange));
        await AssertWarehouseResult(response, reader);
    }

    [Fact]
    public async Task ExistingAndNewTokensKeepStableSubjectWhenOldUsernameIsReassigned()
    {
        var reader = await CreateUser("rename", allowRead: true);
        using var originalClient = fixture.CreateClient();
        var originalToken = await GrantAccessToken(originalClient, reader);
        using var before = await List(originalClient, originalToken);
        await AssertWarehouseResult(before, reader);

        var renamed = reader with { Username = reader.Username + "-current" };
        await using (var connection = await OpenSql())
        {
            using var rename = connection.CreateCommand();
            rename.CommandText = "UPDATE dbo.Users SET Username = @name, NormalizedUsername = @normalized WHERE UserId = @id";
            rename.Parameters.AddWithValue("@name", renamed.Username);
            rename.Parameters.AddWithValue("@normalized", renamed.Username.ToUpperInvariant());
            rename.Parameters.AddWithValue("@id", reader.Id);
            Assert.Equal(1, await rename.ExecuteNonQueryAsync(Cancellation));
        }
        var successor = await CreateUser(reader.Username, allowRead: false, exactUsername: true);
        Assert.NotEqual(reader.Id, successor.Id);

        using var freshClient = fixture.CreateClient();
        using var oldTokenAfterRename = await List(freshClient, originalToken);
        await AssertWarehouseResult(oldTokenAfterRename, renamed);

        var tokenAfterRename = await GrantAccessToken(freshClient, renamed);
        using var newTokenAfterRename = await List(freshClient, tokenAfterRename);
        await AssertWarehouseResult(newTokenAfterRename, renamed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BearerRejectsAccountThatIsMissingOrInactive(bool deleteAccount)
    {
        var reader = await CreateUser("account-state", allowRead: true);
        using var client = fixture.CreateClient();
        var token = await GrantAccessToken(client, reader);
        using var before = await List(client, token);
        await AssertWarehouseResult(before, reader);

        await using (var connection = await OpenSql())
        {
            using var change = connection.CreateCommand();
            change.CommandText = deleteAccount
                ? "DELETE FROM dbo.UserPermissions WHERE UserId = @id; DELETE FROM dbo.Users WHERE UserId = @id;"
                : "UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @id;";
            change.Parameters.AddWithValue("@id", reader.Id);
            Assert.Equal(deleteAccount ? 2 : 1, await change.ExecuteNonQueryAsync(Cancellation));
        }

        using var rejected = await List(client, token);
        await AssertBearerChallenge(rejected);
    }

    [Fact]
    public async Task PrincipalAdapterDoesNotUseNameIdentifierWithoutSubject()
    {
        var reader = await CreateUser("no-subject", allowRead: true);
        var unmapped = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, reader.Id.ToString(CultureInfo.InvariantCulture)),
            new Claim(ClaimTypes.Name, reader.Username)
        ], "test"));
        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var adapter = scope.ServiceProvider.GetRequiredService<IApiPrincipalAdapter>();

        Assert.Null(await adapter.ResolveAsync(unmapped, Cancellation));
    }

    [Fact]
    public async Task AuthClientGrantsAndTokensPersistAcrossHostRestart()
    {
        var reader = await CreateUser("persistent", allowRead: true);
        using var client = fixture.CreateClient();
        var token = await GrantAccessToken(client, reader);
        var before = await ReadStoreState(reader.Id);
        Assert.Equal(1, before.ProofClients);
        Assert.True(before.AuthorizationsForUser > 0);
        Assert.True(before.ValidAccessTokensForUser > 0);

        await fixture.RestartAsync(Cancellation);
        Assert.Equal(before, await ReadStoreState(reader.Id));

        await using var connection = await OpenSql();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT TABLE_NAME
            FROM INFORMATION_SCHEMA.TABLES
            WHERE TABLE_SCHEMA = 'auth' AND TABLE_TYPE = 'BASE TABLE'
            ORDER BY TABLE_NAME COLLATE Latin1_General_100_BIN2
            """;
        await using var tables = await command.ExecuteReaderAsync(Cancellation);
        List<string> authTables = [];
        while (await tables.ReadAsync(Cancellation))
            authTables.Add(tables.GetString(0));
        Assert.Equal(new[] { "BrowserLoginSessions", "ManagedClients", "OpenIddictApplications", "OpenIddictAuthorizations", "OpenIddictScopes",
            "OpenIddictTokens", "TokenFamilies", "__EFMigrationsHistory" },
            authTables);

        using var restartedClient = fixture.CreateClient();
        using var response = await List(restartedClient, token);
        await AssertWarehouseResult(response, reader);
    }

    internal static async Task<string> GrantAccessToken(HttpClient client, FixtureUser user)
    {
        var request = AuthorizationRequest.Create();
        var code = await GrantCode(client, user, request);
        using var exchange = await ExchangeCode(client, code, request.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        return await ReadAccessToken(exchange);
    }

    internal static async Task<string> GrantCode(HttpClient client, FixtureUser user, AuthorizationRequest request)
    {
        var loginUrl = await GetLoginUrl(client, request);
        using var loginPage = await client.GetAsync(loginUrl, Cancellation);
        var loginForm = await ReadForm(loginPage);
        using var login = await SubmitLogin(client, user, loginForm["ReturnUrl"], loginForm[AntiforgeryField]);
        AssertLocalRedirect(login, request.Path);
        using var consentPage = await client.GetAsync(request.Path, Cancellation);
        var consentForm = await ReadForm(consentPage);
        using var consent = await SubmitConsent(client, consentForm, consentForm[AntiforgeryField]);
        return ReadAuthorizationCode(consent, request);
    }

    internal static async Task<Uri> GetLoginUrl(HttpClient client, AuthorizationRequest request)
    {
        using var challenge = await client.GetAsync(request.Path, Cancellation);
        Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
        var login = Assert.IsType<Uri>(challenge.Headers.Location);
        var local = login.IsAbsoluteUri ? login : new Uri(client.BaseAddress!, login);
        Assert.Equal(client.BaseAddress!.GetLeftPart(UriPartial.Authority), local.GetLeftPart(UriPartial.Authority));
        Assert.Equal(LoginPath, local.AbsolutePath);
        Assert.Equal(request.Path, QueryHelpers.ParseQuery(local.Query)["ReturnUrl"].ToString());
        return local;
    }

    internal static async Task<Dictionary<string, string>> ReadForm(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        var page = await response.Content.ReadAsStringAsync(Cancellation);
        var hiddenInputs = Regex.Matches(page, @"<input\b[^>]*\btype=""hidden""[^>]*>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match input in hiddenInputs)
        {
            var name = Regex.Match(input.Value, @"\bname=""([^""]+)""");
            var value = Regex.Match(input.Value, @"\bvalue=""([^""]*)""");
            if (name.Success && value.Success)
                fields.Add(WebUtility.HtmlDecode(name.Groups[1].Value), WebUtility.HtmlDecode(value.Groups[1].Value));
        }

        Assert.True(fields.TryGetValue(AntiforgeryField, out var csrf) && !string.IsNullOrWhiteSpace(csrf),
            "Expected a populated antiforgery form field.");
        return fields;
    }

    private static Task<HttpResponseMessage> SubmitLogin(HttpClient client, FixtureUser user, string returnUrl, string? csrf) =>
        PostForm(client, LoginPath, new Dictionary<string, string>
        {
            ["Username"] = user.Username,
            ["Password"] = user.Password,
            ["ReturnUrl"] = returnUrl
        }, AntiforgeryField, csrf);

    internal static Task<HttpResponseMessage> SubmitConsent(HttpClient client, Dictionary<string, string> form, string? csrf)
    {
        var fields = new Dictionary<string, string>(form) { ["Decision"] = "Allow" };
        fields.Remove(AntiforgeryField);
        return PostForm(client, AuthorizePath, fields, AntiforgeryField, csrf);
    }

    internal static Task<HttpResponseMessage> ExchangeCode(HttpClient client, string code, string? verifier,
        string clientId = ClientId, string redirectUri = RedirectUri) =>
        PostForm(client, TokenPath, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["code"] = code
        }, "code_verifier", verifier);

    private static async Task<HttpResponseMessage> PostForm(HttpClient client, string location,
        Dictionary<string, string> fields, string optionalField, string? optionalValue)
    {
        if (optionalValue is not null)
            fields.Add(optionalField, optionalValue);
        using var form = new FormUrlEncodedContent(fields);
        return await client.PostAsync(location, form, Cancellation);
    }

    private static void AssertLocalRedirect(HttpResponseMessage response, string path)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var redirect = Assert.IsType<Uri>(response.Headers.Location);
        Assert.False(redirect.IsAbsoluteUri);
        Assert.Equal(path, redirect.OriginalString);
    }

    internal static string ReadAuthorizationCode(HttpResponseMessage response, AuthorizationRequest request)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var callback = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal(request.RedirectUri, callback.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(callback.Query);
        Assert.True(string.Equals(request.State, query["state"], StringComparison.Ordinal),
            "The authorize callback did not preserve state.");
        Assert.False(query.ContainsKey("error"), "The authorize callback contained an OAuth error.");
        var code = query["code"].ToString();
        Assert.True(!string.IsNullOrWhiteSpace(code), "Expected an authorization code.");
        return code;
    }

    private static async Task<string> ReadAccessToken(HttpResponseMessage response)
    {
        using var body = await ReadJson(response);
        Assert.Equal("Bearer", body.RootElement.GetProperty("token_type").GetString(), ignoreCase: true);
        var token = body.RootElement.GetProperty("access_token").GetString();
        Assert.True(!string.IsNullOrWhiteSpace(token), "Expected a bearer access token.");
        Assert.False(body.RootElement.TryGetProperty("refresh_token", out _));
        return token!;
    }

    internal static async Task<HttpResponseMessage> List(HttpClient client, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, WarehouseList) { Content = JsonContent.Create(new { }) };
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, Cancellation);
    }

    internal static async Task AssertWarehouseResult(HttpResponseMessage response, FixtureUser expectedUser)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expectedUser.Id.ToString(CultureInfo.InvariantCulture),
            Assert.Single(response.Headers.GetValues("X-Test-User-Id")));
        Assert.Equal(expectedUser.Username, Assert.Single(response.Headers.GetValues("X-Test-Username")));
        using var body = await ReadJson(response);
        var entity = Assert.Single(body.RootElement.GetProperty("Entities").EnumerateArray());
        Assert.Equal(Guid.Parse("00000000-0000-4000-8000-000000000001"), entity.GetProperty("WarehouseId").GetGuid());
        Assert.Equal("SAPI-DEMO", entity.GetProperty("Code").GetString());
        Assert.Equal("Synthetic Warehouse", entity.GetProperty("Name").GetString());
    }

    private static async Task AssertBearerChallenge(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Contains(response.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Bearer");
        Assert.False(response.Headers.Contains("X-Test-User-Id"));
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var denial = await ReadJson(response);
        Assert.Equal("NotLoggedIn", denial.RootElement.GetProperty("Error").GetProperty("Code").GetString());
        Assert.False(denial.RootElement.TryGetProperty("Entities", out _));
    }

    internal static async Task<JsonDocument> ReadJson(HttpResponseMessage response)
    {
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
    }

    private Task<SqlConnection> OpenSql() => OpenSql(fixture);

    private static async Task<SqlConnection> OpenSql(ApiFixture fixture)
    {
        var connection = new SqlConnection(fixture.ConnectionString);
        try
        {
            await connection.OpenAsync(Cancellation);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private Task<FixtureUser> CreateUser(string name, bool allowRead, bool exactUsername = false) =>
        CreateUser(fixture, name, allowRead, exactUsername);

    internal static async Task<FixtureUser> CreateUser(ApiFixture fixture, string name, bool allowRead,
        bool exactUsername = false)
    {
        var username = exactUsername ? name : $"sapi-{name}-{Guid.NewGuid():N}";
        var password = RandomProof();
        var salt = RandomProof()[..5];
        var hash = UserHelper.CalculateHash(password, salt);

        await using var connection = await OpenSql(fixture);
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO dbo.Users (Username, NormalizedUsername, DisplayName, Source, PasswordHash,
                PasswordSalt, InsertDate, InsertUserId, IsActive)
            VALUES (@name, @normalized, @name, 'site', @hash, @salt, SYSUTCDATETIME(), 1, 1);
            DECLARE @id int = CONVERT(int, SCOPE_IDENTITY());
            IF @allowRead = 1
                INSERT INTO dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@id, 'Warehouse:Read', 1);
            SELECT @id;
            """;
        command.Parameters.AddWithValue("@name", username);
        command.Parameters.AddWithValue("@normalized", username.ToUpperInvariant());
        command.Parameters.AddWithValue("@hash", hash);
        command.Parameters.AddWithValue("@salt", salt);
        command.Parameters.AddWithValue("@allowRead", allowRead);
        var id = Assert.IsType<int>(await command.ExecuteScalarAsync(Cancellation));
        return new FixtureUser(id, username, password);
    }

    private async Task<StoreState> ReadStoreState(int userId)
    {
        await using var connection = await OpenSql();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT
                (SELECT COUNT(*) FROM auth.OpenIddictApplications WHERE ClientId = @client),
                (SELECT COUNT(*) FROM auth.OpenIddictAuthorizations a
                    INNER JOIN auth.OpenIddictApplications c ON a.ApplicationId = c.Id
                    WHERE c.ClientId = @client AND a.Subject = @subject),
                (SELECT COUNT(*) FROM auth.OpenIddictTokens t
                    INNER JOIN auth.OpenIddictAuthorizations a ON t.AuthorizationId = a.Id
                    INNER JOIN auth.OpenIddictApplications c ON t.ApplicationId = c.Id AND a.ApplicationId = c.Id
                    WHERE c.ClientId = @client AND t.Subject = @subject AND a.Subject = @subject
                        AND t.Type = @accessTokenType AND t.Status = @validStatus)
            """;
        command.Parameters.AddWithValue("@subject", userId.ToString(CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@client", ClientId);
        command.Parameters.AddWithValue("@accessTokenType", OpenIddictConstants.TokenTypeIdentifiers.AccessToken);
        command.Parameters.AddWithValue("@validStatus", OpenIddictConstants.Statuses.Valid);
        await using var counts = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await counts.ReadAsync(Cancellation));
        return new StoreState(counts.GetInt32(0), counts.GetInt32(1), counts.GetInt32(2));
    }

    private static string RandomProof() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    internal sealed record FixtureUser(int Id, string Username, string Password);

    private sealed record StoreState(int ProofClients, int AuthorizationsForUser, int ValidAccessTokensForUser);

    internal sealed record AuthorizationRequest(string Path, string Verifier, string State, string? RedirectUri)
    {
        public static AuthorizationRequest Create(string? method = "S256", string clientId = ClientId,
            string? redirectUri = AuthenticationProofTests.RedirectUri, string scope = "warehouse.read")
        {
            var verifier = RandomProof();
            var state = RandomProof();
            var query = new Dictionary<string, string?>
            {
                ["response_type"] = "code",
                ["client_id"] = clientId,
                ["redirect_uri"] = redirectUri,
                ["scope"] = scope,
                ["state"] = state
            };
            if (method is not null)
            {
                var challenge = method == "S256"
                    ? WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
                    : verifier;
                query.Add("code_challenge", challenge);
                query.Add("code_challenge_method", method);
            }
            return new AuthorizationRequest(QueryHelpers.AddQueryString(AuthorizePath, query), verifier, state, redirectUri);
        }
    }
}
