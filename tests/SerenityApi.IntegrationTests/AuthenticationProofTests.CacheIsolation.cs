using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SerenityApi.Authentication;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    [Fact]
    public async Task ProfileAndSessionsStayPrivateAcrossUsersAtAResponseCachingProxy()
    {
        const string sessionsPath = "/api/v1/sessions";
        const string controlPath = "/public-cache-control";
        var reader = await CreateUser("cache-reader", allowRead: true);
        var other = await CreateUser("cache-other", allowRead: false);
        using var readerBrowser = fixture.CreateClient();
        using var otherBrowser = fixture.CreateClient();
        var readerToken = await GrantAccessToken(readerBrowser, reader);
        var otherToken = await GrantAccessToken(otherBrowser, other);
        var readerSubject = reader.Id.ToString(CultureInfo.InvariantCulture);
        var otherSubject = other.Id.ToString(CultureInfo.InvariantCulture);
        var readerSession = await ReadSessionId(readerSubject);
        var otherSession = await ReadSessionId(otherSubject);
        Assert.NotEqual(readerSession, otherSession);

        using var origin = fixture.CreateClient();
        var controlHits = 0;
        var proxyBuilder = WebApplication.CreateBuilder();
        proxyBuilder.WebHost.UseTestServer();
        proxyBuilder.Logging.ClearProviders();
        proxyBuilder.Services.AddResponseCaching();
        await using var proxy = proxyBuilder.Build();
        proxy.UseResponseCaching();
        proxy.Run(async context =>
        {
            if (context.Request.Path == controlPath)
            {
                context.Response.Headers.CacheControl = "public, max-age=60";
                await context.Response.WriteAsync(Interlocked.Increment(ref controlHits).ToString(CultureInfo.InvariantCulture));
                return;
            }

            using var upstreamRequest = new HttpRequestMessage(HttpMethod.Get, context.Request.Path.Value);
            if (context.Request.Headers.TryGetValue("Authorization", out var bearer))
                upstreamRequest.Headers.TryAddWithoutValidation("Authorization", bearer.ToArray());
            using var upstream = await origin.SendAsync(upstreamRequest, context.RequestAborted);
            context.Response.StatusCode = (int)upstream.StatusCode;
            foreach (var header in upstream.Headers.Concat(upstream.Content.Headers))
                context.Response.Headers[header.Key] = header.Value.ToArray();
            await upstream.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
        });
        await proxy.StartAsync(Cancellation);
        using var throughProxy = proxy.GetTestClient();

        Assert.Equal("1", await throughProxy.GetStringAsync(controlPath, Cancellation));
        Assert.Equal("1", await throughProxy.GetStringAsync(controlPath, Cancellation));
        Assert.Equal(1, controlHits);

        await AssertCaller(readerToken, readerSubject, reader.Username, ["Warehouse:Read"], readerSession);
        await AssertCaller(otherToken, otherSubject, other.Username, [], otherSession);
        await AssertCaller(readerToken, readerSubject, reader.Username, ["Warehouse:Read"], readerSession);

        foreach (var path in new[] { MePath, sessionsPath })
        {
            using var anonymous = await throughProxy.GetAsync(path, Cancellation);
            await AssertBearerChallenge(anonymous);
            Assert.True(anonymous.Headers.CacheControl?.NoStore);
        }

        async Task<Guid> ReadSessionId(string subject)
        {
            await using var scope = fixture.Host.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<AuthDbContext>().TokenFamilies
                .Where(family => family.Subject == subject)
                .Select(family => family.Id)
                .SingleAsync(Cancellation);
        }

        async Task AssertCaller(string token, string subject, string displayName, string[] permissions, Guid sessionId)
        {
            using var profile = await ReadPrivateJson(MePath, token);
            AssertFields(profile.RootElement, "Subject", "DisplayName", "Permissions", "Operations");
            Assert.Equal(subject, profile.RootElement.GetProperty("Subject").GetString());
            Assert.Equal(displayName, profile.RootElement.GetProperty("DisplayName").GetString());
            Assert.Equal(permissions, profile.RootElement.GetProperty("Permissions").EnumerateArray().Select(item => item.GetString()));

            Assert.Equal(permissions.Contains("Warehouse:Read"), profile.RootElement.GetProperty("Operations")
                .EnumerateArray().Any(operation => operation.GetString() == "WarehouseList"));

            using var sessions = await ReadPrivateJson(sessionsPath, token);
            AssertFields(sessions.RootElement, "Entities");
            var session = Assert.Single(sessions.RootElement.GetProperty("Entities").EnumerateArray());
            AssertFields(session, "SessionId", "IsCurrent", "CreatedAt", "LastSeenAt", "AbsoluteExpiresAt", "ClientId");
            Assert.Equal(sessionId, session.GetProperty("SessionId").GetGuid());
            Assert.True(session.GetProperty("IsCurrent").GetBoolean());
        }

        async Task<JsonDocument> ReadPrivateJson(string path, string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await throughProxy.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Null(response.Headers.Age);
            return await ReadJson(response);
        }

        static void AssertFields(JsonElement json, params string[] names) =>
            Assert.Equal(names.Order(StringComparer.Ordinal),
                json.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
    }
}
