using Microsoft.Data.SqlClient;
using System.Net;
using System.Net.Http.Headers;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class TenantAuthorityTests
{
    private const string TenantWebOrigin = "http://127.0.0.1:4173";

    [Theory]
    [InlineData(Path)]
    [InlineData("/api/v2/me")]
    public async Task TenantReadPreflightAllowsOnlyApprovedOriginMethodAndHeaders(string path)
    {
        using var api = fixture.CreateClient();
        using var allowed = await Preflight(TenantWebOrigin, "GET", "authorization,x-tenant-id");
        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        AssertTenantCorsOrigin(allowed);
        Assert.Equal(new[] { "GET" }, CorsValues(allowed, "Access-Control-Allow-Methods"));
        var allowedHeaders = CorsValues(allowed, "Access-Control-Allow-Headers");
        Assert.Contains("Authorization", allowedHeaders, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(Header, allowedHeaders, StringComparer.OrdinalIgnoreCase);

        using var unapprovedOrigin = await Preflight("https://unapproved.example", "GET", "authorization,x-tenant-id");
        Assert.Empty(CorsValues(unapprovedOrigin, "Access-Control-Allow-Origin"));

        // A 204 for an allowed origin can still deny a requested header or method in the browser.
        using var unapprovedHeader = await Preflight(TenantWebOrigin, "GET", "authorization,x-unapproved");
        Assert.DoesNotContain("x-unapproved", CorsValues(unapprovedHeader, "Access-Control-Allow-Headers"),
            StringComparer.OrdinalIgnoreCase);
        using var unapprovedMethod = await Preflight(TenantWebOrigin, "POST", "authorization,x-tenant-id");
        Assert.DoesNotContain("POST", CorsValues(unapprovedMethod, "Access-Control-Allow-Methods"),
            StringComparer.OrdinalIgnoreCase);

        async Task<HttpResponseMessage> Preflight(string origin, string method, string headers)
        {
            using var request = new HttpRequestMessage(HttpMethod.Options, path);
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", method);
            request.Headers.Add("Access-Control-Request-Headers", headers);
            return await api.SendAsync(request, Cancellation);
        }
    }

    [Fact]
    public async Task CrossOriginContextReturnsBoundTenantAndRejectsInvalidAuthority()
    {
        var (a, b, _, _, both) = await Seed();
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var token = await Issue(browser, both, a);

        using (var allowed = await Get(token.Access, a))
        {
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
            AssertTenantCorsOrigin(allowed);
            Assert.True(allowed.Headers.CacheControl?.NoStore);
            using var json = await ReadJson(allowed);
            Assert.Equal(a, json.RootElement.GetProperty("TenantId").GetGuid());
            Assert.Equal(both.Id, json.RootElement.GetProperty("UserId").GetInt32());
        }

        using (var unapprovedOrigin = await Get(token.Access, a, "https://unapproved.example"))
            Assert.Empty(CorsValues(unapprovedOrigin, "Access-Control-Allow-Origin"));

        await AssertRejected(await Get(null, a));
        await AssertRejected(await Get(token.Access, b));

        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(Cancellation);
        await Sql(sql, """
            UPDATE auth.TokenFamilies SET RevokedAt = SYSUTCDATETIME()
            WHERE TenantId = @tenant AND Subject = CONVERT(nvarchar(20), @user);
            """, new("@tenant", a), new("@user", both.Id));
        await AssertRejected(await Get(token.Access, a));

        async Task<HttpResponseMessage> Get(string? access, Guid tenant, string origin = TenantWebOrigin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Path);
            request.Headers.Add("Origin", origin);
            request.Headers.Add(Header, tenant.ToString("D"));
            if (access is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            return await api.SendAsync(request, Cancellation);
        }

        static async Task AssertRejected(HttpResponseMessage response)
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                AssertTenantCorsOrigin(response);
                Assert.True(response.Headers.CacheControl?.NoStore);
                using var json = await ReadJson(response);
                Assert.False(json.RootElement.TryGetProperty("TenantId", out _));
            }
        }
    }

    private static void AssertTenantCorsOrigin(HttpResponseMessage response)
    {
        Assert.Equal(TenantWebOrigin, Assert.Single(CorsValues(response, "Access-Control-Allow-Origin")));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    private static string[] CorsValues(HttpResponseMessage response, string header) =>
        response.Headers.TryGetValues(header, out var values)
            ? values.SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries)).ToArray()
            : [];
}
