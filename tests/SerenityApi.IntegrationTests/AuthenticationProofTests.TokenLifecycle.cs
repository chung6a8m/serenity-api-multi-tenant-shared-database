using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Validation;
using Xunit;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    private const string WarehouseRead = "warehouse.read";
    private const string OfflineWarehouseRead = "warehouse.read offline_access";

    [Fact]
    public async Task AuthorizationCodeOnlyIssuesTokensOnce()
    {
        var user = await CreateUser("code-once", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var request = AuthorizationRequest.Create();
        var code = await GrantCode(browser, user, request);
        using var first = await ExchangeCode(api, code, request.Verifier);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var firstUse = await List(api, await ReadAccessToken(first));
        await AssertWarehouseResult(firstUse, user);

        using var second = await ExchangeCode(api, code, request.Verifier);
        await AssertTokenError(second, Errors.InvalidGrant);
    }

    [Fact]
    public async Task PasswordAndImplicitGrantsAreUnavailable()
    {
        using var api = fixture.CreateClient();
        using var passwordResponse = await PostForm(api, TokenPath, new Dictionary<string, string>
        {
            [Parameters.ClientId] = ClientId,
            [Parameters.GrantType] = GrantTypes.Password
        }, Parameters.Scope, WarehouseRead);
        await AssertTokenError(passwordResponse, Errors.UnsupportedGrantType);

        var authorize = AuthorizationRequest.Create();
        var implicitPath = authorize.Path.Replace("response_type=code", "response_type=token", StringComparison.Ordinal);
        using var implicitResponse = await api.GetAsync(implicitPath, Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, implicitResponse.StatusCode);
        Assert.Null(implicitResponse.Headers.Location);
        var responseLines = (await implicitResponse.Content.ReadAsStringAsync(Cancellation))
            .Split('\n', StringSplitOptions.TrimEntries);
        Assert.Contains("error:unsupported_response_type", responseLines);
    }

    [Fact]
    public async Task UnknownScopeIsRejectedBeforeConsent()
    {
        using var browser = fixture.CreateClient();
        var request = AuthorizationRequest.Create(scope: WarehouseRead + " fixture.unknown");
        await AssertAuthorizationRequestError(browser, request, Errors.InvalidScope);
    }

    [Fact]
    public async Task OfflineAccessRequiresClientRefreshPermission()
    {
        const string limitedClient = "sapi-lifecycle-no-refresh";
        const string callback = WebProbeCallback;
        await RegisterLifecycleClient(limitedClient, callback, additionalScope: null);
        using var browser = fixture.CreateClient();
        var offline = AuthorizationRequest.Create(clientId: limitedClient, redirectUri: callback, scope: OfflineWarehouseRead);
        await AssertAuthorizationRequestError(browser, offline, Errors.InvalidRequest);

        var user = await CreateUser("no-offline", allowRead: true);
        var online = AuthorizationRequest.Create(clientId: limitedClient, redirectUri: callback);
        var code = await GrantCode(browser, user, online);
        using var wrongClient = await ExchangeCode(browser, code, online.Verifier, WebProbeId, callback);
        await AssertTokenError(wrongClient, Errors.InvalidGrant);
        using var exchange = await ExchangeCode(browser, code, online.Verifier, limitedClient, callback);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        using var response = await List(browser, await ReadAccessToken(exchange));
        await AssertWarehouseResult(response, user);
    }

    [Fact]
    public async Task RefreshCannotSwitchClientOrAddAnUngrantedScope()
    {
        const string registeredScope = "fixture.extra";
        const string refreshClient = "sapi-lifecycle-refresh";
        const string callback = "https://refresh.example.test/callback";
        await RegisterLifecycleClient(refreshClient, callback, registeredScope);
        var user = await CreateUser("restricted-refresh", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var unpermitted = AuthorizationRequest.Create(scope: WarehouseRead + " " + registeredScope);
        await AssertAuthorizationRequestError(browser, unpermitted, Errors.InvalidRequest);
        using var initial = await GrantTokenResponse(browser, user, OfflineWarehouseRead, refreshClient, callback);
        var refresh = RequiredToken(initial.RootElement, Parameters.RefreshToken);

        using var wrongClient = await Refresh(api, refresh, DotNetProbeId);
        await AssertTokenError(wrongClient, Errors.InvalidGrant);
        using var scopeExpansion = await Refresh(api, refresh, refreshClient, OfflineWarehouseRead + " " + registeredScope);
        await AssertTokenError(scopeExpansion, Errors.InvalidGrant);

        using var correct = await Refresh(api, refresh, refreshClient, OfflineWarehouseRead);
        Assert.Equal(HttpStatusCode.OK, correct.StatusCode);
        using var result = await ReadJson(correct);
        if (result.RootElement.TryGetProperty(Parameters.Scope, out var effectiveScope))
            Assert.DoesNotContain(registeredScope, effectiveScope.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        using var access = await List(api, RequiredToken(result.RootElement, Parameters.AccessToken));
        await AssertWarehouseResult(access, user);
    }

    [Fact]
    public async Task WarehouseRejectsIdentityAndRefreshTokens()
    {
        var user = await CreateUser("token-type", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        using var tokens = await GrantTokenResponse(browser, user, OfflineWarehouseRead + " openid");
        using var access = await List(api, RequiredToken(tokens.RootElement, Parameters.AccessToken));
        await AssertWarehouseResult(access, user);

        foreach (var type in new[] { Parameters.IdToken, Parameters.RefreshToken })
        {
            using var rejected = await List(api, RequiredToken(tokens.RootElement, type));
            await AssertBearerChallenge(rejected);
        }
    }

    [Theory]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("signing-key")]
    public async Task WarehouseRejectsAccessTokensFromAnIncompatibleIssuerConfiguration(string difference)
    {
        var user = await CreateUser("token-validation", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        using var good = await List(api, await GrantAccessToken(browser, user));
        await AssertWarehouseResult(good, user);

        // Each host issues a real access token using the same SQL store; only the named server setting differs.
        using var otherKey = RSA.Create(2048);
        using var root = fixture.CreateHost();
        using var other = root.WithWebHostBuilder(host => host.ConfigureServices(services =>
        {
            if (difference == "issuer")
            {
                services.Configure<OpenIddictServerOptions>(options =>
                    options.Issuer = new Uri("https://other-issuer.example.test/"));
            }
            else if (difference == "audience")
            {
                const string alternateResource = "fixture-other-resource";
                new OpenIddictServerBuilder(services).AddEventHandler<OpenIddictServerEvents.ProcessSignInContext>(handler => handler
                    .SetOrder(OpenIddictServerHandlers.PrepareAccessTokenPrincipal.Descriptor.Order + 500)
                    .UseInlineHandler(context =>
                    {
                        context.AccessTokenPrincipal?.SetAudiences(alternateResource);
                        return ValueTask.CompletedTask;
                    }));
                services.Configure<OpenIddictValidationOptions>(options =>
                {
                    options.Audiences.Clear();
                    options.Audiences.Add(alternateResource);
                });
            }
            else
            {
                services.Configure<OpenIddictServerOptions>(options =>
                {
                    options.SigningCredentials.Clear();
                    options.SigningCredentials.Add(new SigningCredentials(new RsaSecurityKey(otherKey), SecurityAlgorithms.RsaSha256));
                });
            }
        }));
        using var otherBrowser = other.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = difference == "issuer" ? new Uri("https://other-issuer.example.test") : api.BaseAddress!
        });
        var incompatible = await GrantAccessToken(otherBrowser, user);
        using var validAtIssuer = await List(otherBrowser, incompatible);
        await AssertWarehouseResult(validAtIssuer, user);
        using var rejected = await List(api, incompatible);
        await AssertBearerChallenge(rejected);
    }

    [Fact]
    public async Task WarehouseRejectsExpiredAccessToken()
    {
        var user = await CreateUser("expired-access", allowRead: true);
        using var api = fixture.CreateClient();
        var token = await GrantAccessToken(api, user);
        using var before = await List(api, token);
        await AssertWarehouseResult(before, user);

        using var root = fixture.CreateHost();
        using var later = root.WithWebHostBuilder(host => host.ConfigureServices(services =>
            services.Configure<OpenIddictValidationOptions>(options => options.TimeProvider = new LaterClock())));
        using var laterApi = later.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = api.BaseAddress! });
        using var rejected = await List(laterApi, token);
        await AssertBearerChallenge(rejected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WarehouseRejectsAnIndependentlyRevokedAccessTokenOrGrant(bool revokeTokenEntry)
    {
        var user = await CreateUser("revoke-entry", allowRead: true);
        using var api = fixture.CreateClient();
        var accessToken = await GrantAccessToken(api, user);
        using var before = await List(api, accessToken);
        await AssertWarehouseResult(before, user);

        var (tokenId, authorizationId, tokenStatus, authorizationStatus) = await ReadAccessEntry(user);
        Assert.Equal(Statuses.Valid, tokenStatus);
        Assert.Equal(Statuses.Valid, authorizationStatus);
        // A separate host commits to SQL while the API instance remains warm.
        await using var revoker = fixture.CreateHost();
        await using (var scope = revoker.Services.CreateAsyncScope())
        {
            if (revokeTokenEntry)
            {
                var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
                var token = await tokens.FindByIdAsync(tokenId, Cancellation);
                Assert.NotNull(token);
                Assert.True(await tokens.TryRevokeAsync(token, Cancellation));
            }
            else
            {
                var authorizations = scope.ServiceProvider.GetRequiredService<IOpenIddictAuthorizationManager>();
                var grant = await authorizations.FindByIdAsync(authorizationId, Cancellation);
                Assert.NotNull(grant);
                Assert.True(await authorizations.TryRevokeAsync(grant, Cancellation));
            }
        }

        var committed = await ReadAccessEntry(user);
        Assert.Equal(revokeTokenEntry ? Statuses.Revoked : Statuses.Valid, committed.TokenStatus);
        Assert.Equal(revokeTokenEntry ? Statuses.Valid : Statuses.Revoked, committed.AuthorizationStatus);
        using var rejected = await List(api, accessToken);
        await AssertBearerChallenge(rejected);
    }

    [Fact]
    public async Task RefreshKeepsTheStableSubjectWhenUsernameIsReassigned()
    {
        var user = await CreateUser("refresh-rename", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        using var tokens = await GrantTokenResponse(browser, user, OfflineWarehouseRead);
        var originalAccess = RequiredToken(tokens.RootElement, Parameters.AccessToken);
        var originalRefresh = RequiredToken(tokens.RootElement, Parameters.RefreshToken);
        using var before = await List(api, originalAccess);
        await AssertWarehouseResult(before, user);

        var renamed = user with { Username = user.Username + "-new" };
        await using (var connection = await OpenSql())
        {
            using var rename = connection.CreateCommand();
            rename.CommandText = "UPDATE dbo.Users SET Username = @name, NormalizedUsername = @normalized WHERE UserId = @id";
            rename.Parameters.AddWithValue("@name", renamed.Username);
            rename.Parameters.AddWithValue("@normalized", renamed.Username.ToUpperInvariant());
            rename.Parameters.AddWithValue("@id", user.Id);
            Assert.Equal(1, await rename.ExecuteNonQueryAsync(Cancellation));
        }
        var successor = await CreateUser(user.Username, allowRead: false, exactUsername: true);
        Assert.NotEqual(user.Id, successor.Id);
        using var successorBrowser = fixture.CreateClient();
        using var successorRequest = await List(api, await GrantAccessToken(successorBrowser, successor));
        Assert.Equal(HttpStatusCode.Forbidden, successorRequest.StatusCode);

        var restrictedId = Guid.NewGuid();
        await using var scopeConnection = await OpenSql();
        try
        {
            using var seed = scopeConnection.CreateCommand();
            seed.CommandText = """
                INSERT INTO dbo.Warehouses (WarehouseId, Code, Name, ReadOwnerUserId)
                VALUES (@id, 'RENAME-SCOPE', 'Successor private warehouse', @owner);
                """;
            seed.Parameters.AddWithValue("@id", restrictedId);
            seed.Parameters.AddWithValue("@owner", successor.Id);
            Assert.Equal(1, await seed.ExecuteNonQueryAsync(Cancellation));

            await AssertRenamedIdentity(originalAccess);

            using var refresh = await Refresh(api, originalRefresh, WebProbeId);
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
            using var rotated = await ReadJson(refresh);
            await AssertRenamedIdentity(RequiredToken(rotated.RootElement, Parameters.AccessToken));

            using var freshBrowser = fixture.CreateClient();
            await AssertRenamedIdentity(await GrantAccessToken(freshBrowser, renamed));
        }
        finally
        {
            using var cleanup = scopeConnection.CreateCommand();
            cleanup.CommandText = "DELETE FROM dbo.Warehouses WHERE WarehouseId = @id";
            cleanup.Parameters.AddWithValue("@id", restrictedId);
            await cleanup.ExecuteNonQueryAsync(CancellationToken.None);
        }

        async Task AssertRenamedIdentity(string access)
        {
            using var profile = await GetMe(api, access);
            await AssertRenamedProfile(profile, user.Id);

            using var warehouses = await List(api, access);
            await AssertWarehouseResult(warehouses, renamed);
        }
    }

    internal static async Task AssertRenamedProfile(HttpResponseMessage profile, int userId)
    {
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        using var body = await ReadJson(profile);
        Assert.Equal(userId.ToString(CultureInfo.InvariantCulture),
            body.RootElement.GetProperty("Subject").GetString());
        Assert.Equal("Warehouse:Read",
            Assert.Single(body.RootElement.GetProperty("Permissions").EnumerateArray()).GetString());
    }

    private static async Task<JsonDocument> GrantTokenResponse(HttpClient browser, FixtureUser user, string scope,
        string clientId = WebProbeId, string redirect = WebProbeCallback)
    {
        var request = AuthorizationRequest.Create(clientId: clientId, redirectUri: redirect, scope: scope);
        var code = await GrantCode(browser, user, request);
        using var exchange = await ExchangeCode(browser, code, request.Verifier, clientId, redirect);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        return await ReadJson(exchange);
    }

    private static Task<HttpResponseMessage> Refresh(HttpClient api, string refresh, string clientId, string? scope = null) =>
        PostForm(api, TokenPath, new Dictionary<string, string>
        {
            [Parameters.ClientId] = clientId,
            [Parameters.GrantType] = GrantTypes.RefreshToken,
            [Parameters.RefreshToken] = refresh
        }, Parameters.Scope, scope);

    private static string RequiredToken(JsonElement response, string type)
    {
        Assert.True(response.TryGetProperty(type, out var property), $"Expected the {type} field.");
        var token = property.GetString();
        Assert.False(string.IsNullOrEmpty(token), $"Expected a non-empty {type}.");
        return token!;
    }

    private static async Task AssertTokenError(HttpResponseMessage response, string error)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = await ReadJson(response);
        Assert.Equal(error, body.RootElement.GetProperty(Parameters.Error).GetString());
        Assert.False(body.RootElement.TryGetProperty(Parameters.AccessToken, out _));
        Assert.False(body.RootElement.TryGetProperty(Parameters.RefreshToken, out _));
    }

    private static async Task AssertAuthorizationRequestError(HttpClient browser, AuthorizationRequest request, string error)
    {
        using var response = await browser.GetAsync(request.Path, Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        var lines = (await response.Content.ReadAsStringAsync(Cancellation)).Split('\n', StringSplitOptions.TrimEntries);
        Assert.Contains($"error:{error}", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("code:", StringComparison.Ordinal));
    }

    private async Task RegisterLifecycleClient(string client, string redirect, string? additionalScope)
    {
        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = client,
            ClientType = ClientTypes.Public,
            RedirectUris = { new Uri(redirect) },
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.ResponseTypes.Code,
                Permissions.Prefixes.Scope + WarehouseRead
            }
        };
        if (additionalScope is not null)
        {
            var scopes = scope.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>();
            await scopes.CreateAsync(new OpenIddictScopeDescriptor { Name = additionalScope }, Cancellation);
            descriptor.Permissions.Add(Permissions.Prefixes.Scope + additionalScope);
            descriptor.Permissions.Add(Permissions.GrantTypes.RefreshToken);
        }
        await applications.CreateAsync(descriptor, Cancellation);
    }

    private async Task<(string TokenId, string AuthorizationId, string TokenStatus, string AuthorizationStatus)> ReadAccessEntry(FixtureUser user)
    {
        await using var connection = await OpenSql();
        using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT t.Id, a.Id, t.Status, a.Status
            FROM auth.OpenIddictTokens t
            INNER JOIN auth.OpenIddictAuthorizations a ON a.Id = t.AuthorizationId
            WHERE t.Subject = @subject AND t.Type = @type
            """;
        query.Parameters.AddWithValue("@subject", user.Id.ToString(CultureInfo.InvariantCulture));
        query.Parameters.AddWithValue("@type", TokenTypeIdentifiers.AccessToken);
        await using var reader = await query.ExecuteReaderAsync(Cancellation);
        Assert.True(await reader.ReadAsync(Cancellation));
        var entry = (reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3));
        Assert.False(await reader.ReadAsync(Cancellation));
        return entry;
    }

    private sealed class LaterClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddMinutes(6);
    }
}
