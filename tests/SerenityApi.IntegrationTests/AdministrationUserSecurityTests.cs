using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationUserSecurityTests(AdministrationTwoRootsFixture fixture)
    : IClassFixture<AdministrationTwoRootsFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReservedRootRenameAndConcurrentRootDeactivationProtectUsableRoot()
    {
        var first = await SeedRoot("RootFirst");
        var second = await SeedRoot("RootSecond");
        using var firstApi = await SignInRoot(first);
        using var secondApi = await SignInRoot(second);
        var firstVersion = await ReadVersion(firstApi, first.Id);
        var secondVersion = await ReadVersion(secondApi, second.Id);

        using var rename = await Post(firstApi, "Update", new
        {
            UserId = second.Id, Version = secondVersion, Entity = new { Username = "RootElsewhere" }
        });
        Assert.Equal(HttpStatusCode.Forbidden, rename.StatusCode);
        using var self = await Post(firstApi, "Update", new
        {
            UserId = first.Id, Version = firstVersion, Entity = new { IsActive = false }
        });
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);

        var results = await Task.WhenAll(Post(firstApi, "Update", new
        {
            UserId = second.Id, Version = secondVersion, Entity = new { IsActive = false }
        }), Post(secondApi, "Update", new
        {
            UserId = first.Id, Version = firstVersion, Entity = new { IsActive = false }
        }));
        try
        {
            Assert.Single(results, message => message.StatusCode == HttpStatusCode.OK);
            Assert.Single(results, message => message.StatusCode == HttpStatusCode.Unauthorized);
            using var verify = new SqlConnection(fixture.ConnectionString);
            await verify.OpenAsync(Cancellation);
            using var check = verify.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM dbo.Users WHERE IsActive = 1 AND Username IN ('RootFirst', 'RootSecond');";
            Assert.Equal(1, await check.ExecuteScalarAsync(Cancellation));
        }
        finally
        {
            foreach (var response in results)
                response.Dispose();
        }
    }

    private async Task<FixtureUser> SeedRoot(string name)
    {
        var seed = await CreateUser(fixture, "root-fixture", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using var rename = sql.CreateCommand();
        rename.CommandText = "UPDATE dbo.Users SET Username = @name, NormalizedUsername = @normalized WHERE UserId = @id;";
        rename.Parameters.AddWithValue("@name", name);
        rename.Parameters.AddWithValue("@normalized", name.ToUpperInvariant());
        rename.Parameters.AddWithValue("@id", seed.Id);
        await rename.ExecuteNonQueryAsync(Cancellation);
        return seed with { Username = name };
    }

    private async Task<HttpClient> SignInRoot(FixtureUser user)
    {
        using var browser = fixture.CreateClient();
        var auth = AuthorizationRequest.Create(scope: "administration.read administration.write");
        var code = await GrantCode(browser, user, auth);
        using var exchange = await ExchangeCode(browser, code, auth.Verifier);
        using var issued = await ReadJson(exchange);
        var api = fixture.CreateClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            issued.RootElement.GetProperty("access_token").GetString());
        return api;
    }

    private static async Task<Guid> ReadVersion(HttpClient api, int id)
    {
        using var retrieve = await Post(api, "Retrieve", new { UserId = id });
        using var body = await ReadJson(retrieve);
        return body.RootElement.GetProperty("Entity").GetProperty("Version").GetGuid();
    }

    private static async Task<HttpResponseMessage> Post(HttpClient api, string action, object body)
    {
        using var content = JsonContent.Create(body, options: JsonSerializerOptions.Default);
        return await api.PostAsync("/api/v1/Administration/User/" + action, content, Cancellation);
    }
}

public sealed class AdministrationTwoRootsFixture : AuthenticationFixture
{
    protected override void ConfigureHost(IWebHostBuilder builder) =>
        builder.UseSetting("PermissionService:SuperAdmins", "RootFirst,RootSecond");
}
