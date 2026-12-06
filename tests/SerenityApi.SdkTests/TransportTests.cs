using SerenityApi.Sdk;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xunit;
using FixtureApiClient = SerenityApi.SdkTests.Fixture.ApiClient;
using FixtureRequest = SerenityApi.SdkTests.Fixture.FixtureRequest;

namespace SerenityApi.SdkTests;

public class TransportTests
{
    private static readonly Uri Authority = new("https://example.test");

    [Fact]
    public async Task SendsBearerAndPreservesPresenceAndPrecision()
    {
        const string raw = """
            {"Entity":{"Note":null,"Enabled":false,"Count":0,"Text":"","Sequence":"-9223372036854775808","Amount":12345678901234567890.123456780}}
            """;
        using var client = CreateClient(async (request, cancellationToken) =>
        {
            Assert.Equal(new Uri(Authority, "/api/v1/fixture"), request.RequestUri);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("Bearer fixture-access", request.Headers.Authorization?.ToString());
            Assert.Contains(request.Headers.Accept, header => header.MediaType == "application/json");
            Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
            Assert.Equal(raw, await request.Content.ReadAsStringAsync(cancellationToken));
            return Respond(HttpStatusCode.OK, raw);
        });
        var transport = CreateTransport(client);
        var body = JsonSerializer.Deserialize<FixtureBody>(raw)!;
        var result = await transport.SendAsync<FixtureBody>("POST", "/api/v1/fixture", body, TestContext.Current.CancellationToken);

        Assert.True(result.Entity.Note.IsSet);
        Assert.Null(result.Entity.Note.Value);
        Assert.False(result.Entity.Unset.IsSet);
        Assert.Equal(decimal.Parse("12345678901234567890.123456780", System.Globalization.CultureInfo.InvariantCulture),
            result.Entity.Amount.Value);
        Assert.Equal("-9223372036854775808", result.Entity.Sequence.Value.GetString());
        Assert.False(result.Entity.Enabled.Value);
        Assert.Equal(0, result.Entity.Count.Value);
        Assert.Equal("", result.Entity.Text.Value);
    }

    [Fact]
    public async Task MatchesEveryServerWireFixtureCase()
    {
        using var fixture = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "serialization-fixture.json"), TestContext.Current.CancellationToken));
        foreach (var example in fixture.RootElement.EnumerateArray())
        {
            var request = example.GetProperty("Request");
            var response = example.GetProperty("Response");
            using var client = CreateClient(async (message, cancellationToken) =>
            {
                Assert.Equal(new Uri(Authority, "/api/v1/fixture"), message.RequestUri);
                Assert.Equal(HttpMethod.Post, message.Method);
                using var actual = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(cancellationToken));
                AssertFixtureEntity(request.GetProperty("Entity"), actual.RootElement.GetProperty("Entity"));
                return Respond(HttpStatusCode.OK, response.GetRawText());
            });

            var result = await new FixtureApiClient(CreateTransport(client)).RoundTripFixtureAsync(
                request.Deserialize<FixtureRequest>()!, TestContext.Current.CancellationToken);
            AssertFixtureEntity(response.GetProperty("Entity"), JsonSerializer.SerializeToElement(result.Entity));
        }
    }

    [Fact]
    public async Task GetMeRejectsLegacyPayloadWithoutOperations()
    {
        using var client = CreateClient((_, _) => Task.FromResult(Respond(HttpStatusCode.OK,
            """{"Subject":"20","DisplayName":"Synthetic","Permissions":["Warehouse:Read"]}""")));
        using var transport = CreateTransport(client);
        await Assert.ThrowsAsync<ApiProtocolError>(() =>
            new ApiClient(transport).GetMeAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DecodesServiceErrorAndHeadersWithoutReplay()
    {
        var calls = 0;
        using var client = CreateClient((_, _) =>
        {
            calls++;
            var response = Respond(HttpStatusCode.Unauthorized,
                """{"Error":{"Code":"NotLoggedIn","Message":"Unavailable","ErrorId":"abc","Arguments":"WarehouseId"}}""");
            response.Headers.Add("WWW-Authenticate", "Bearer error=\"invalid_token\"");
            response.Headers.Add("Retry-After", "13");
            return Task.FromResult(response);
        });
        var error = await Assert.ThrowsAsync<ApiError>(() => CreateTransport(client).SendAsync<object>(
            "POST", "/api/v1/sessions/revoke-all", new { }, TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.Unauthorized, error.Status);
        Assert.Equal("NotLoggedIn", error.ServiceError?.Code);
        Assert.Equal("Unavailable", error.ServiceError?.Message);
        Assert.Equal("abc", error.ServiceError?.ErrorId);
        Assert.Equal("WarehouseId", error.ServiceError?.Arguments);
        Assert.Equal("Bearer error=\"invalid_token\"", error.WwwAuthenticate);
        Assert.Equal("13", error.RetryAfter);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task DistinguishesProxyHttpErrorsNonJsonSuccessAndLostResponse()
    {
        var calls = 0;
        using var client = CreateClient((_, _) => ++calls switch
        {
            1 => Task.FromResult(Respond(HttpStatusCode.ServiceUnavailable, "<html>proxy</html>", "text/html")),
            2 => Task.FromResult(Respond(HttpStatusCode.OK, "<html>login</html>", "text/html")),
            _ => throw new HttpRequestException("connection closed")
        });
        var transport = CreateTransport(client);
        var cancellationToken = TestContext.Current.CancellationToken;

        var error = await Assert.ThrowsAsync<ApiError>(() => transport.SendAsync<object>("GET", "/api/v1/me", null, cancellationToken));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.Status);
        Assert.Null(error.ServiceError);
        await Assert.ThrowsAsync<ApiProtocolError>(() => transport.SendAsync<object>("GET", "/api/v1/me", null, cancellationToken));
        await Assert.ThrowsAsync<HttpRequestException>(() => transport.SendAsync<object>("POST", "/api/v1/sessions/revoke-all", new { }, cancellationToken));
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task WarehouseUpdatePreservesNullAndFalseAndDoesNotReplayAfterLostResponse()
    {
        var id = Guid.Parse("00000000-0000-4000-8000-000000000001");
        var version = Guid.Parse("00000000-0000-4000-8000-000000000002");
        var calls = 0;
        using var client = CreateClient(async (request, cancellationToken) =>
        {
            calls++;
            Assert.Equal(new Uri(Authority, "/api/v1/Warehouse/Update"), request.RequestUri);
            Assert.Equal(HttpMethod.Post, request.Method);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.Equal(id, body.RootElement.GetProperty("EntityId").GetGuid());
            Assert.Equal(version, body.RootElement.GetProperty("Version").GetGuid());
            AssertFixtureEntity(JsonSerializer.SerializeToElement(new { Note = (string?)null, IsActive = false }),
                body.RootElement.GetProperty("Entity"));
            throw new HttpRequestException("response lost after sending the update");
        });
        var warehouse = new ApiClient(CreateTransport(client));
        var update = new WarehouseUpdateInput
        {
            EntityId = id,
            Version = version,
            Entity = new WarehouseUpdateEntity { Note = new Optional<string?>(null), IsActive = false }
        };

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            warehouse.WarehouseUpdateAsync(update, TestContext.Current.CancellationToken));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task UnknownCharsetOnErrorRetainsStatusAndRetryAfter()
    {
        using var client = CreateClient((_, _) =>
        {
            var response = Respond(HttpStatusCode.TooManyRequests, """{"Error":{"Code":"TooManyRequests"}}""");
            response.Content.Headers.ContentType!.CharSet = "unknown-charset";
            response.Headers.Add("Retry-After", "13");
            return Task.FromResult(response);
        });

        var error = await Assert.ThrowsAsync<ApiError>(() => CreateTransport(client).SendAsync<object>(
            "GET", "/api/v1/me", null, TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.TooManyRequests, error.Status);
        Assert.Equal("13", error.RetryAfter);
        Assert.Null(error.ServiceError);
    }

    [Fact]
    public async Task UnknownCharsetOnSuccessIsAProtocolError()
    {
        using var client = CreateClient((_, _) =>
        {
            var response = Respond(HttpStatusCode.OK, "{}");
            response.Content.Headers.ContentType!.CharSet = "\"unknown-charset\"";
            return Task.FromResult(response);
        });

        await Assert.ThrowsAsync<ApiProtocolError>(() => CreateTransport(client).SendAsync<object>(
            "GET", "/api/v1/me", null, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("//elsewhere.test/api/v1/me")]
    [InlineData("/\\elsewhere.test/api/v1/me")]
    [InlineData("https://elsewhere.test/api/v1/me")]
    public async Task RejectsPathsThatCouldForwardABearer(string path)
    {
        using var client = CreateClient((_, _) => throw new InvalidOperationException("Unexpected HTTP request"));
        var transport = new ApiTransport(client, _ => throw new InvalidOperationException("Unexpected access token request"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            transport.SendAsync<object>("GET", path, null, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ConcurrentWaitersShareRotationEvenWhenACallerCancels()
    {
        var rotation = new TaskCompletionSource<TokenSet>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var session = new RefreshSession(FixtureTokens(), previous =>
        {
            Assert.Equal("fixture-refresh", previous);
            Interlocked.Increment(ref calls);
            return rotation.Task;
        });
        using var abort = new CancellationTokenSource();
        var cancellationToken = TestContext.Current.CancellationToken;
        var cancelledWait = session.GetAccessTokenAsync(abort.Token).AsTask();
        var first = session.GetAccessTokenAsync(cancellationToken).AsTask();
        var second = session.GetAccessTokenAsync(cancellationToken).AsTask();
        abort.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledWait);
        rotation.SetResult(new TokenSet("replacement", "rotated", TimeSpan.FromMinutes(5)));

        Assert.Equal(new[] { "replacement", "replacement" }, await Task.WhenAll(first, second));
        Assert.Equal("replacement", await session.GetAccessTokenAsync(cancellationToken));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task FailedOrClearedSessionCannotReuseOrRestoreAnOldFamily()
    {
        var calls = 0;
        var session = new RefreshSession(FixtureTokens(), _ =>
        {
            calls++;
            throw new HttpRequestException("response lost");
        });
        var cancellationToken = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => session.GetAccessTokenAsync(cancellationToken).AsTask());
        await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => session.GetAccessTokenAsync(cancellationToken).AsTask());
        Assert.Equal(1, calls);

        var rotation = new TaskCompletionSource<TokenSet>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleared = new RefreshSession(FixtureTokens(), _ => rotation.Task);
        var pending = cleared.GetAccessTokenAsync(cancellationToken).AsTask();
        cleared.Clear();
        rotation.SetResult(new TokenSet("replacement", "rotated", TimeSpan.FromMinutes(5)));
        await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => pending);
        await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => cleared.GetAccessTokenAsync(cancellationToken).AsTask());
    }

    private static HttpClient CreateClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply) =>
        new(new FixtureHandler(reply)) { BaseAddress = Authority };

    private static ApiTransport CreateTransport(HttpClient client) =>
        new(client, _ => ValueTask.FromResult("fixture-access"));

    private static HttpResponseMessage Respond(HttpStatusCode status, string body, string mediaType = "application/json") =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    private static TokenSet FixtureTokens() => new("fixture-access", "fixture-refresh", TimeSpan.FromSeconds(1));

    private static void AssertFixtureEntity(JsonElement expected, JsonElement actual)
    {
        Assert.Equal(expected.EnumerateObject().Count(), actual.EnumerateObject().Count());
        foreach (var property in expected.EnumerateObject())
        {
            var value = actual.GetProperty(property.Name);
            Assert.Equal(property.Value.ValueKind, value.ValueKind);
            switch (property.Name)
            {
                case "Amount":
                    Assert.Equal(decimal.GetBits(property.Value.GetDecimal()), decimal.GetBits(value.GetDecimal()));
                    break;
                case "CapturedAt":
                case "OffsetAt":
                    Assert.True(property.Value.GetDateTimeOffset().EqualsExact(value.GetDateTimeOffset()));
                    break;
                default:
                    Assert.True(JsonElement.DeepEquals(property.Value, value));
                    break;
            }
        }
    }

    private sealed class FixtureHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            reply(request, cancellationToken);
    }

    private sealed record FixtureBody(FixtureEntity Entity);

    private sealed record FixtureEntity
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public Optional<string?> Unset { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public Optional<string?> Note { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public Optional<bool> Enabled { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public Optional<int> Count { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public Optional<string> Text { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public Optional<int> Int32 { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public Optional<JsonElement> Sequence { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public Optional<decimal> Amount { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public Optional<DateOnly> BusinessDate { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public Optional<DateTimeOffset> CapturedAt { get; init; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public Optional<DateTimeOffset> OffsetAt { get; init; }
    }
}
