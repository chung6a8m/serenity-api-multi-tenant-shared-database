using System.Net;
using Microsoft.Data.SqlClient;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class OperationCapabilityMatrixTests
{
    [Fact]
    public async Task PublishedSessionOperationsApplyOnlyToTheCallersSessions()
    {
        var owner = await CreateUser(fixture, "matrix-session-owner", allowRead: false);
        var other = await CreateUser(fixture, "matrix-session-other", allowRead: false);
        using var current = await SignIn(owner, AdminRead);
        using var owned = await SignIn(owner, AdminRead);
        using var foreign = await SignIn(other, AdminRead);
        var receipts = new List<CapabilityReceipt>();
        try
        {
            var operations = await ReadOperations(current);
            Assert.Equal(BearerOperations, operations);
            var ownedId = await CurrentSession(owned);
            var foreignId = await CurrentSession(foreign);
            using var list = await current.GetAsync("/api/v1/sessions", Cancellation);
            receipts.Add(await Measure("sessions", "list-own", AdminRead, [], "ListSessions", true, operations, list));
            Assert.True(list.Headers.CacheControl?.NoStore);
            using var body = await ReadJson(list);
            var ids = body.RootElement.GetProperty("Entities").EnumerateArray()
                .Select(session => session.GetProperty("SessionId").GetGuid()).ToArray();
            Assert.Equal(2, ids.Length);
            Assert.Contains(ownedId, ids);
            Assert.DoesNotContain(foreignId, ids);

            using var rejectForeign = await Post(current, "sessions/revoke", new { SessionId = foreignId });
            receipts.Add(await Measure("sessions", "foreign-target", AdminRead, [], "RevokeSession", true, operations,
                rejectForeign, HttpStatusCode.NotFound, "EntityNotFound"));
            using var revoke = await Post(current, "sessions/revoke", new { SessionId = ownedId });
            receipts.Add(await Measure("sessions", "own-target", AdminRead, [], "RevokeSession", true, operations, revoke));
            await AssertRevokedProfile(owned, "revoked-own-target");
            Assert.Equal(foreignId, await CurrentSession(foreign));

            using var revokeAll = await Post(current, "sessions/revoke-all", new { });
            receipts.Add(await Measure("sessions", "revoke-all-own", AdminRead, [], "RevokeAllSessions", true, operations, revokeAll));
            await AssertRevokedProfile(current, "revoked-current");
            Assert.Equal(foreignId, await CurrentSession(foreign));
        }
        finally
        {
            WriteReceipt("sessions.json", receipts);
        }
        Assert.All(receipts, AssertReceipt);

        async Task AssertRevokedProfile(HttpClient api, string profile)
        {
            using var response = await api.GetAsync("/api/v1/me", Cancellation);
            receipts.Add(await Measure("sessions", profile, AdminRead, [], "GetMe", false, [], response,
                HttpStatusCode.Unauthorized, "NotLoggedIn"));
            Assert.Contains("error=\"invalid_token\"", Assert.Single(response.Headers.WwwAuthenticate).Parameter);
        }
    }

    [Fact]
    public async Task WarmedCapabilityProfileRequiresBearerAndLivePermissionAuthority()
    {
        var user = await CreateUser(fixture, "matrix-outage", allowRead: true);
        using var cookieOnly = fixture.CreateClient();
        using var api = await SignIn(user, "warehouse.read");
        _ = await GrantAccessToken(cookieOnly, user);
        var receipts = new List<CapabilityReceipt>();
        try
        {
            var warmed = await ReadOperations(api);
            Assert.Contains("WarehouseList", warmed);
            using var cookieResponse = await cookieOnly.GetAsync("/api/v1/me", Cancellation);
            receipts.Add(await Measure("boundaries", "cookie-only", "", [WarehouseRead], "GetMe", false, [], cookieResponse,
                HttpStatusCode.Unauthorized, "NotLoggedIn"));

            await RenameAuthority("dbo.PermissionGeneration", "CapabilityFixturePermissionGeneration", Cancellation);
            try
            {
                using var outage = await api.GetAsync("/api/v1/me", Cancellation);
                receipts.Add(await Measure("boundaries", "permission-authority-outage", "warehouse.read", [WarehouseRead],
                    "GetMe", false, [], outage, HttpStatusCode.ServiceUnavailable, "SecurityAuthorityUnavailable"));
                Assert.Empty(outage.Headers.WwwAuthenticate);
            }
            finally
            {
                await RenameAuthority("dbo.CapabilityFixturePermissionGeneration", "PermissionGeneration", CancellationToken.None);
            }
            Assert.Equal(warmed, await ReadOperations(api));
        }
        finally
        {
            WriteReceipt("boundaries.json", receipts);
        }
        Assert.All(receipts, AssertReceipt);
    }

    private static async Task<Guid> CurrentSession(HttpClient api)
    {
        using var response = await api.GetAsync("/api/v1/sessions", Cancellation);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await ReadJson(response);
        return Assert.Single(body.RootElement.GetProperty("Entities").EnumerateArray(),
            session => session.GetProperty("IsCurrent").GetBoolean()).GetProperty("SessionId").GetGuid();
    }

    private async Task RenameAuthority(string currentName, string newName, CancellationToken cancellationToken)
    {
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(cancellationToken);
        using var command = sql.CreateCommand();
        command.CommandText = "EXEC sys.sp_rename @current, @new, 'OBJECT';";
        command.Parameters.AddWithValue("@current", currentName);
        command.Parameters.AddWithValue("@new", newName);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
