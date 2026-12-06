using Microsoft.Data.SqlClient;
using SerenityApi.Authentication;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationUserWriteTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CreateUsesModernCredentialsSparseUpdateRejectsStaleVersionAndPasswordRevokesAccess()
    {
        var actor = await CreateUser(fixture, "administration-writer", allowRead: false);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync(Cancellation);
        using (var grant = connection.CreateCommand())
        {
            grant.CommandText = """
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
                    VALUES (@id, 'Administration:Security', 1), (@id, 'Administration:Credentials', 1);
                """;
            grant.Parameters.AddWithValue("@id", actor.Id);
            await grant.ExecuteNonQueryAsync(Cancellation);
        }

        using var browser = fixture.CreateClient();
        var auth = AuthorizationRequest.Create(scope: "administration.read administration.write");
        var code = await GrantCode(browser, actor, auth);
        using var exchange = await ExchangeCode(browser, code, auth.Verifier);
        using var issued = await ReadJson(exchange);
        using var api = fixture.CreateClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            issued.RootElement.GetProperty("access_token").GetString());

        var username = "managed-test-" + Guid.NewGuid().ToString("N");
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        using (var reserved = await Post(api, "Create", new
        {
            Username = "ADMIN", DisplayName = "Reserved", InitialPassword = password
        }))
            Assert.Equal(HttpStatusCode.Forbidden, reserved.StatusCode);
        using var create = await Post(api, "Create", new
        {
            Username = username, DisplayName = "Created user", Email = "synthetic@example.test", InitialPassword = password
        });
        Assert.Equal(HttpStatusCode.OK, create.StatusCode);
        using var result = await ReadJson(create);
        var id = result.RootElement.GetProperty("UserId").GetInt32();
        var version = result.RootElement.GetProperty("Version").GetGuid();
        using var userBrowser = fixture.CreateClient();
        using var heldBrowser = fixture.CreateClient();
        var user = new FixtureUser(id, username, password);
        var issuedRequest = AuthorizationRequest.Create(clientId: ProofAuthentication.DotNetProbeClientId,
            redirectUri: ProofAuthentication.DotNetProbeRedirectUri, scope: "warehouse.read offline_access");
        var issuedCode = await GrantCode(userBrowser, user, issuedRequest);
        using var original = await ExchangeCode(userBrowser, issuedCode, issuedRequest.Verifier,
            ProofAuthentication.DotNetProbeClientId, ProofAuthentication.DotNetProbeRedirectUri);
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);
        using var originalTokens = await ReadJson(original);
        var oldToken = originalTokens.RootElement.GetProperty("access_token").GetString();
        var oldRefresh = originalTokens.RootElement.GetProperty("refresh_token").GetString();
        var heldCode = await GrantCode(heldBrowser, user, issuedRequest);

        using var update = await Post(api, "Update", new { UserId = id, Version = version, Entity = new { DisplayName = "Updated name" } });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var updated = await ReadJson(update);
        var revised = updated.RootElement.GetProperty("Version").GetGuid();
        Assert.NotEqual(version, revised);
        using var stale = await Post(api, "Update", new { UserId = id, Version = version, Entity = new { Email = (string?)null } });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        using var retrieve = await Post(api, "Retrieve", new { UserId = id });
        using var retrieved = await ReadJson(retrieve);
        Assert.Equal("synthetic@example.test", retrieved.RootElement.GetProperty("Entity").GetProperty("Email").GetString());

        using (var invalidRoleField = await Post(api, "Update", new
        {
            UserId = id, Version = revised, Entity = new { Roles = new[] { 1 } }
        }))
            Assert.Equal(HttpStatusCode.BadRequest, invalidRoleField.StatusCode);
        using (var failedChange = connection.CreateCommand())
        {
            failedChange.CommandText = """
                CREATE TRIGGER dbo.SyntheticAdministrationAuditFailure ON dbo.AdministrationAudit AFTER INSERT AS
                    THROW 51023, 'Synthetic administration rollback fixture', 1;
                """;
            await failedChange.ExecuteNonQueryAsync(Cancellation);
        }
        try
        {
            using var rejectedAudit = await Post(api, "SetPassword", new
            {
                UserId = id, Version = revised, NewPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24))
            });
            Assert.Equal(HttpStatusCode.InternalServerError, rejectedAudit.StatusCode);
            using var old = fixture.CreateClient();
            old.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldToken);
            using var stillActive = await old.GetAsync("/api/v1/me", Cancellation);
            Assert.Equal(HttpStatusCode.OK, stillActive.StatusCode);
            using var rolledBack = await Post(api, "Retrieve", new { UserId = id });
            using var restored = await ReadJson(rolledBack);
            Assert.Equal(revised, restored.RootElement.GetProperty("Entity").GetProperty("Version").GetGuid());
        }
        finally
        {
            using var recover = connection.CreateCommand();
            recover.CommandText = "DROP TRIGGER dbo.SyntheticAdministrationAuditFailure;";
            await recover.ExecuteNonQueryAsync(CancellationToken.None);
        }

        using var replacement = await Post(api, "SetPassword", new
        {
            UserId = id, Version = revised, NewPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24))
        });
        Assert.Equal(HttpStatusCode.OK, replacement.StatusCode);
        using var oldCaller = fixture.CreateClient();
        oldCaller.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldToken);
        using var rejected = await oldCaller.GetAsync("/api/v1/me", Cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        using var protocol = fixture.CreateClient();
        using var staleCode = await ExchangeCode(protocol, heldCode, issuedRequest.Verifier,
            ProofAuthentication.DotNetProbeClientId, ProofAuthentication.DotNetProbeRedirectUri);
        Assert.Equal(HttpStatusCode.BadRequest, staleCode.StatusCode);
        using var refresh = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ProofAuthentication.DotNetProbeClientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = oldRefresh!
        });
        using var staleRefresh = await protocol.PostAsync("/connect/token", refresh, Cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, staleRefresh.StatusCode);
        using var staleGrant = await ReadJson(staleRefresh);
        Assert.Equal("invalid_grant", staleGrant.RootElement.GetProperty("error").GetString());
        await GetLoginUrl(heldBrowser, issuedRequest);
    }

    private static async Task<HttpResponseMessage> Post(HttpClient api, string action, object body)
    {
        using var content = JsonContent.Create(body, options: JsonSerializerOptions.Default);
        return await api.PostAsync("/api/v1/Administration/User/" + action, content, Cancellation);
    }
}
