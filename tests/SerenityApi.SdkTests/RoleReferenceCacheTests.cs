using SerenityApi.Sdk;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace SerenityApi.SdkTests;

public sealed class RoleReferenceCacheTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LateResponsesCannotPopulateNewContext(bool revalidate, bool forbidden)
    {
        var clock = new Clock();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var count = 0;
        using var aHttp = Http(async (request, _) =>
        {
            if (++count == (revalidate ? 2 : 1))
            {
                Assert.Equal(revalidate ? "v1.A" : null, await Revision(request));
                entered.SetResult();
                await release.Task;
                return forbidden ? new(HttpStatusCode.Forbidden) : Full("late A");
            }
            return Full("A");
        });
        using var bHttp = Http((_, _) => Task.FromResult(Full("B")));
        using var a = Transport(aHttp);
        using var b = Transport(bHttp);
        var aClient = new ApiClient(a);
        var cache = new RoleReferenceCache(aClient, clock);

        if (revalidate)
        {
            Assert.Equal("A", (await cache.GetAsync())[0].RoleName);
            clock.Advance();
        }

        var old = cache.GetAsync();
        await entered.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Same(old, cache.GetAsync());
        cache.SetClient(new(b));
        Assert.Equal("B", (await cache.GetAsync())[0].RoleName);
        cache.SetClient(aClient);
        release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => old);
        Assert.Equal("A", (await cache.GetAsync())[0].RoleName);
        cache.Invalidate();
        Assert.Equal("A", (await cache.GetAsync())[0].RoleName);
        Assert.Equal(revalidate ? 4 : 3, count);
        cache.SetClient(null);
        await Assert.ThrowsAsync<ApiProtocolError>(() => cache.GetAsync());
    }

    [Fact]
    public async Task RevalidatesAndClearsOnAuthorizationErrors()
    {
        var clock = new Clock();
        var revisions = new List<string?>();
        var bearers = new List<string?>();
        var bearer = "first-token";
        var replies = new Queue<HttpResponseMessage>([
            Unchanged("v1.A"), Full("A"), Unchanged("v1.A"), new(HttpStatusCode.ServiceUnavailable),
            new(HttpStatusCode.Conflict), new(HttpStatusCode.Forbidden), Full("B"), new(HttpStatusCode.Unauthorized),
            Unchanged("v1.B"), Unchanged("v1.B")]);
        using var http = Http(async (request, _) =>
        {
            revisions.Add(await Revision(request));
            bearers.Add(request.Headers.Authorization?.Parameter);
            return replies.Dequeue();
        });
        using var transport = new ApiTransport(http, _ => ValueTask.FromResult(bearer));
        var cache = new RoleReferenceCache(new(transport), clock);

        var a = await cache.GetAsync();
        bearer = "rotated-token";
        Assert.Same(a, await cache.GetAsync());
        clock.Advance();
        Assert.Same(a, await cache.GetAsync());
        Assert.Equal(new[] { "first-token", "first-token", "rotated-token" }, bearers);
        clock.Advance();
        foreach (var status in new[] { HttpStatusCode.ServiceUnavailable, HttpStatusCode.Conflict, HttpStatusCode.Forbidden })
            Assert.Equal(status, (await Assert.ThrowsAsync<ApiError>(() => cache.GetAsync())).Status);
        Assert.Equal("B", (await cache.GetAsync())[0].RoleName);
        clock.Advance();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Assert.ThrowsAsync<ApiError>(() => cache.GetAsync())).Status);
        await Assert.ThrowsAsync<ApiProtocolError>(() => cache.GetAsync());
        Assert.Equal(new[] { null, null, "v1.A", "v1.A", "v1.A", "v1.A", null, "v1.B", null, null }, revisions);
    }

    private static ApiTransport Transport(HttpClient http) => new(http, _ => new("opaque"));
    private static HttpClient Http(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) =>
        new(new Handler(respond)) { BaseAddress = new("https://localhost") };

    private static HttpResponseMessage Full(string name) => new()
    {
        Content = JsonContent.Create(new
        {
            Revision = "v1." + name, Unchanged = false, Entities = new[] { new { RoleId = 1, RoleName = name } }
        }, options: JsonSerializerOptions.Default)
    };
    private static HttpResponseMessage Unchanged(string revision) => new()
    {
        Content = JsonContent.Create(new { Revision = revision, Unchanged = true, Entities = Array.Empty<object>() },
            options: JsonSerializerOptions.Default)
    };

    private static async Task<string?> Revision(HttpRequestMessage request)
    {
        using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return json.RootElement.TryGetProperty("KnownRevision", out var property) ? property.GetString() : null;
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            respond(request, cancellationToken);
    }

    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public void Advance() => ticks += TimeSpan.FromSeconds(30).Ticks;
    }
}
