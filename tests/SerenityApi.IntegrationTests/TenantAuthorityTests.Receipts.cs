using Microsoft.Data.SqlClient;
using System.Globalization;
using System.Text.Json;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class TenantAuthorityTests
{
    internal static void RecordReceipt(string scenario, string kind, object observed) =>
        TestContext.Current.TestOutputHelper!.WriteLine("MTSD-02A-RECEIPT " + JsonSerializer.Serialize(new
        {
            Scenario = scenario, Kind = kind, Observed = observed
        }));

    private static async Task<JsonElement> RecordHttpAsync(string scenario, HttpResponseMessage response)
    {
        using var document = await ReadJson(response);
        var body = document.RootElement;
        var request = response.RequestMessage;
        Assert.NotNull(request);
        // Project only the proof fields. Never serialize an HTTP message, form, cookie or token.
        RecordReceipt(scenario, "http", new
        {
            Request = new
            {
                Method = request.Method.Method, Path = request.RequestUri!.AbsolutePath,
                Authorization = request.Headers.Authorization is null ? null : "[redacted]",
                Body = request.Content is null ? null : "[redacted]"
            },
            Response = new
            {
                Status = (int)response.StatusCode, CacheControl = response.Headers.CacheControl?.ToString(),
                Body = new
                {
                    TenantId = body.TryGetProperty("TenantId", out var tenant) ? tenant.GetGuid() : (Guid?)null,
                    UserId = body.TryGetProperty("UserId", out var user) ? user.GetInt32() : (int?)null,
                    Status = body.TryGetProperty("Status", out var status) ? status.GetString() : null,
                    OAuthError = body.TryGetProperty("error", out var error) ? error.GetString() : null,
                    ErrorCode = body.TryGetProperty("Error", out var apiError) ? apiError.GetProperty("Code").GetString() : null
                }
            }
        });
        return body.Clone();
    }

    private static async Task<(long? Revision, Guid? Stamp, long Generation)> RecordAuthorityAsync(
        SqlConnection connection, string phase, Guid tenant, int user)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT t.SecurityRevision, m.IsActive, m.SecurityRevision, m.MembershipStamp,
                   f.TenantId, f.TenantAuthorityVersion, f.RefreshGeneration
            FROM auth.TokenFamilies f
            INNER JOIN dbo.Tenants t ON t.TenantId = f.TenantId
            LEFT JOIN dbo.TenantMemberships m ON m.TenantId = t.TenantId AND m.UserId = @user
            WHERE f.TenantId = @tenant AND f.Subject = @subject;
            """;
        command.Parameters.AddWithValue("@tenant", tenant);
        command.Parameters.AddWithValue("@user", user);
        command.Parameters.AddWithValue("@subject", user.ToString(CultureInfo.InvariantCulture));
        await using var row = await command.ExecuteReaderAsync(Cancellation);
        Assert.True(await row.ReadAsync(Cancellation));
        var revision = row.IsDBNull(2) ? null : (long?)row.GetInt64(2);
        var stamp = row.IsDBNull(3) ? null : (Guid?)row.GetGuid(3);
        var generation = row.GetInt64(6);
        RecordReceipt(phase, "sql", new
        {
            SqlVersion = connection.ServerVersion, TenantId = tenant, UserId = user,
            TenantRevision = row.GetInt64(0),
            MembershipActive = row.IsDBNull(1) ? null : (bool?)row.GetBoolean(1),
            MembershipRevision = revision, MembershipStamp = stamp,
            FamilyTenant = row.GetGuid(4), FamilyAuthorityVersion = row.GetString(5), RefreshGeneration = generation
        });
        Assert.False(await row.ReadAsync(Cancellation));
        return (revision, stamp, generation);
    }
}
