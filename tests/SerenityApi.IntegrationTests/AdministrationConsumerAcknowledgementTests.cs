using Microsoft.Data.SqlClient;
using SerenityApi.Sdk;
using System.Net;
using System.Security.Cryptography;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationConsumerAcknowledgementTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DotnetSdkDoesNotReplayAfterCommittedUserAssociationAndPasswordCommands()
    {
        var actor = await CreateUser(fixture, "ack-actor", allowRead: false);
        var subject = await CreateUser(fixture, "ack-target", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using (var grants = sql.CreateCommand())
        {
            grants.CommandText = """
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
                VALUES (@actor, 'Administration:Security', 1), (@actor, 'Administration:Credentials', 1);
                """;
            grants.Parameters.AddWithValue("@actor", actor.Id);
            await grants.ExecuteNonQueryAsync(Cancellation);
        }

        using var browser = fixture.CreateClient();
        var auth = AuthorizationRequest.Create(scope: "administration.read administration.write");
        var code = await GrantCode(browser, actor, auth);
        using var exchange = await ExchangeCode(browser, code, auth.Verifier);
        using var credentials = await ReadJson(exchange);
        var bearer = credentials.RootElement.GetProperty("access_token").GetString()!;
        using var drop = new DropAfterResponse();
        using var transport = new ApiTransport(fixture.Host.CreateDefaultClient(new Uri("https://localhost"), drop),
            _ => ValueTask.FromResult(bearer));
        var api = new ApiClient(transport);
        var userRequest = new AdminUserIdRequest { UserId = subject.Id };

        var before = (await api.AdminUserRetrieveAsync(userRequest, Cancellation)).Entity;
        await Lost("User/Update", () => api.AdminUserUpdateAsync(new()
        {
            UserId = subject.Id, Version = before.Version,
            Entity = new AdminUserPatch { DisplayName = "Acknowledgement fixture" }
        }, Cancellation));
        var after = (await api.AdminUserRetrieveAsync(userRequest, Cancellation)).Entity;
        Assert.Equal("Acknowledgement fixture", after.DisplayName);
        Assert.NotEqual(before.Version, after.Version);

        var role = await api.AdminRoleCreateAsync(new() { RoleName = "Acknowledgement role" }, Cancellation);
        await Lost("UserRole/Update", () => api.AdminUserRoleUpdateAsync(new()
        {
            UserId = subject.Id, Version = after.Version, RoleIds = [role.RoleId]
        }, Cancellation));
        var memberships = await api.AdminUserRoleListAsync(userRequest, Cancellation);
        Assert.Equal(role.RoleId, Assert.Single(memberships.RoleIds));

        await Lost("User/SetPassword", () => api.AdminUserSetPasswordAsync(new()
        {
            UserId = subject.Id, Version = memberships.Version,
            NewPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24))
        }, Cancellation));
        using var audit = sql.CreateCommand();
        audit.CommandText = """
            SELECT Operation, COUNT(*) FROM dbo.AdministrationAudit
            WHERE TargetId = @user AND Operation IN ('UserUpdate', 'UserRoleUpdate', 'UserSetPassword')
            GROUP BY Operation;
            """;
        audit.Parameters.AddWithValue("@user", subject.Id);
        await using var entries = await audit.ExecuteReaderAsync(Cancellation);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        while (await entries.ReadAsync(Cancellation))
            counts.Add(entries.GetString(0), entries.GetInt32(1));
        Assert.Equal(3, counts.Count);
        Assert.All(counts.Values, count => Assert.Equal(1, count));

        async Task Lost(string path, Func<Task> invoke)
        {
            var beforeCount = drop.Dropped;
            drop.Path = "/api/v1/Administration/" + path;
            await Assert.ThrowsAsync<HttpRequestException>(invoke);
            Assert.Equal(beforeCount + 1, drop.Dropped);
            drop.Path = null;
        }
    }

    private sealed class DropAfterResponse : DelegatingHandler
    {
        public string? Path { get; set; }
        public int Dropped { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (request.RequestUri?.AbsolutePath != Path)
                return response;
            using (response)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                await response.Content.ReadAsByteArrayAsync(cancellationToken);
            }
            Dropped++;
            throw new HttpRequestException("Synthetic acknowledgement was lost after the committed response.");
        }
    }
}
