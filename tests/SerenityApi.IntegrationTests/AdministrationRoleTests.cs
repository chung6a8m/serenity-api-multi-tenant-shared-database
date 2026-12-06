using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Serenity.Abstractions;
using SerenityApi.Sdk;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationRoleTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RoleNamesAndVersionedReplacementProtectMemberships()
    {
        var actor = await CreateUser(fixture, "role-admin", allowRead: true);
        var target = await CreateUser(fixture, "role-target", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using (var grant = sql.CreateCommand())
        {
            grant.CommandText = "INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@id, 'Administration:Security', 1);";
            grant.Parameters.AddWithValue("@id", actor.Id);
            await grant.ExecuteNonQueryAsync(Cancellation);
        }

        using var api = await SignIn(actor);
        using var created = await Post(api, "Role/Create", new { RoleName = "  Synthetic role  " });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        using var role = await ReadJson(created);
        var roleId = role.RootElement.GetProperty("RoleId").GetInt32();
        var roleVersion = role.RootElement.GetProperty("Version").GetGuid();
        using var duplicate = await Post(api, "Role/Create", new { RoleName = "synthetic ROLE" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        fixture.Host.Services.GetRequiredService<ITwoLevelCache>().Memory.Set("ImplicitPermissions",
            (IDictionary<string, HashSet<string>>)new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["Role:PrivilegedRoleFixture"] = new(StringComparer.OrdinalIgnoreCase) { "Administration:Credentials" }
            });
        using var deniedRename = await Post(api, "Role/Update", new
        {
            RoleId = roleId, Version = roleVersion, Entity = new { RoleName = "PrivilegedRoleFixture" }
        });
        Assert.Equal(HttpStatusCode.Forbidden, deniedRename.StatusCode);
        using var renamed = await Post(api, "Role/Update", new
        {
            RoleId = roleId, Version = roleVersion, Entity = new { RoleName = "Renamed synthetic role" }
        });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        using var newRole = await ReadJson(renamed);
        roleVersion = newRole.RootElement.GetProperty("Version").GetGuid();

        using var initial = await Post(api, "UserRole/List", new { UserId = target.Id });
        using var list = await ReadJson(initial);
        var userVersion = list.RootElement.GetProperty("Version").GetGuid();

        using var assigned = await Post(api, "UserRole/Update", new
        {
            UserId = target.Id, Version = userVersion, RoleIds = new[] { roleId }
        });
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        using var received = await ReadJson(assigned);
        var next = received.RootElement.GetProperty("Version").GetGuid();
        Assert.NotEqual(next, userVersion);
        using var stale = await Post(api, "UserRole/Update", new { UserId = target.Id, Version = userVersion, RoleIds = Array.Empty<int>() });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var inUse = await Post(api, "Role/Delete", new { RoleId = roleId, Version = roleVersion });
        Assert.Equal(HttpStatusCode.Conflict, inUse.StatusCode);

        using var cleared = await Post(api, "UserRole/Update", new { UserId = target.Id, Version = next, RoleIds = Array.Empty<int>() });
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        using var empty = await ReadJson(cleared);
        var unassignedVersion = empty.RootElement.GetProperty("Version").GetGuid();
        var deletion = Post(api, "Role/Delete", new { RoleId = roleId, Version = roleVersion });
        var assignment = Post(api, "UserRole/Update", new
        {
            UserId = target.Id, Version = unassignedVersion, RoleIds = new[] { roleId }
        });
        using var deleted = await deletion;
        using var reassigned = await assignment;
        if (deleted.StatusCode == HttpStatusCode.OK)
            Assert.Equal(HttpStatusCode.BadRequest, reassigned.StatusCode);
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, deleted.StatusCode);
            Assert.Equal(HttpStatusCode.OK, reassigned.StatusCode);
        }
    }

    [Fact]
    public async Task GeneratedClientCanReplaceOneThousandMembershipsAsACompleteSet()
    {
        var actor = await CreateUser(fixture, "role-limit-actor", allowRead: false);
        var source = await CreateUser(fixture, "role-limit-source", allowRead: false);
        var target = await CreateUser(fixture, "role-limit-target", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        using (var seed = sql.CreateCommand())
        {
            seed.CommandText = """
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@actor, 'Administration:Security', 1);
                ;WITH numbers AS (
                    SELECT TOP (1000) ROW_NUMBER() OVER (ORDER BY a.object_id, b.object_id) n
                    FROM sys.all_objects a CROSS JOIN sys.all_objects b
                )
                INSERT dbo.Roles (RoleName) SELECT CONCAT(N'Native max-set fixture ', n) FROM numbers;
                INSERT dbo.UserRoles (UserId, RoleId)
                    SELECT @source, RoleId FROM dbo.Roles WHERE RoleName LIKE 'Native max-set fixture %';
                """;
            seed.Parameters.AddWithValue("@actor", actor.Id);
            seed.Parameters.AddWithValue("@source", source.Id);
            await seed.ExecuteNonQueryAsync(Cancellation);
        }

        using var http = await SignIn(actor);
        var bearer = http.DefaultRequestHeaders.Authorization!.Parameter!;
        http.DefaultRequestHeaders.Authorization = null;
        using var transport = new ApiTransport(http, _ => ValueTask.FromResult(bearer));
        var sdk = new ApiClient(transport);
        var existing = await sdk.AdminUserRoleListAsync(new AdminUserIdRequest { UserId = source.Id }, Cancellation);
        Assert.Equal(1000, existing.RoleIds.Length);
        var before = await sdk.AdminUserRoleListAsync(new AdminUserIdRequest { UserId = target.Id }, Cancellation);
        var updated = await sdk.AdminUserRoleUpdateAsync(new AdminUserRoleUpdateRequest
        {
            UserId = target.Id, Version = before.Version, RoleIds = existing.RoleIds
        }, Cancellation);
        Assert.NotEqual(before.Version, updated.Version);
        var after = await sdk.AdminUserRoleListAsync(new AdminUserIdRequest { UserId = target.Id }, Cancellation);
        Assert.Equal(updated.Version, after.Version);
        Assert.Equal(existing.RoleIds, after.RoleIds);
    }

    private async Task<HttpClient> SignIn(FixtureUser user)
    {
        using var browser = fixture.CreateClient();
        var auth = AuthorizationRequest.Create(scope: "administration.read administration.write");
        var code = await GrantCode(browser, user, auth);
        using var exchange = await ExchangeCode(browser, code, auth.Verifier);
        using var token = await ReadJson(exchange);
        var api = fixture.CreateClient();
        api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            token.RootElement.GetProperty("access_token").GetString());
        return api;
    }

    private static async Task<HttpResponseMessage> Post(HttpClient api, string path, object body)
    {
        using var content = JsonContent.Create(body, options: JsonSerializerOptions.Default);
        return await api.PostAsync("/api/v1/Administration/" + path, content, Cancellation);
    }
}
