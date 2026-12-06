using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using SerenityApi.DotnetProbe;
using SerenityApi.Sdk;
using Xunit;

namespace SerenityApi.SdkTests;

public sealed class NativeProbeTests
{
    [Fact]
    public async Task LostRotationResponseDiscardsFamilyAndNeverSubmitsOldTokenAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        using var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null);
        var directory = Directory.CreateTempSubdirectory("sapi-native-test-");
        try
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps(certificate)));
            await using var app = builder.Build();
            var requests = 0;
            string? consumed = null;
            var oldTokenOnDiskAtRotation = true;
            var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var disconnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            app.MapPost("/connect/token", async (HttpContext context) =>
            {
                var form = await context.Request.ReadFormAsync(context.RequestAborted);
                consumed = form["refresh_token"];
                Interlocked.Increment(ref requests);
                oldTokenOnDiskAtRotation = directory.GetFiles("*.dpapi").Length != 0;
                received.TrySetResult();
                await disconnect.Task.WaitAsync(context.RequestAborted);
                context.Abort();
            });
            await app.StartAsync(cancellationToken);
            var authority = new Uri(Assert.Single(app.Urls));
            var profile = NativeAuthorization.DevelopmentProfile(authority, write: false);
            using var store = OperatingSystem.IsWindows() ? WindowsRefreshTokenStore.Open(directory.FullName, profile) : null;
            var initial = new TokenSet("fixture-access", "fixture-old-refresh", TimeSpan.FromSeconds(1));
            store?.Save(initial.RefreshToken, "20");
            if (store is not null)
            {
                Assert.Equal(initial.RefreshToken, store.Read());
                Assert.DoesNotContain("fixture-old-refresh", System.Text.Encoding.UTF8.GetString(
                    await File.ReadAllBytesAsync(Assert.Single(directory.GetFiles("*.dpapi")).FullName, cancellationToken)));
                Assert.Throws<IOException>(() =>
                {
                    using var contender = WindowsRefreshTokenStore.Open(directory.FullName, profile);
                });
            }

            using var http = new HttpClient(new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, presented, _, _) => certificate.Thumbprint == presented?.Thumbprint
            });
            var lifecycle = new RefreshSession(initial, token => NativeAuthorization.RotateAsync(http, profile, token, store));
            var first = lifecycle.GetAccessTokenAsync(cancellationToken).AsTask();
            await received.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            var second = lifecycle.GetAccessTokenAsync(cancellationToken).AsTask();
            disconnect.SetResult();
            await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => first);
            await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => second);
            await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => lifecycle.GetAccessTokenAsync(cancellationToken).AsTask());
            Assert.Equal(initial.RefreshToken, consumed);
            Assert.Equal(1, requests);
            Assert.False(oldTokenOnDiskAtRotation);
            Assert.Null(store?.Read());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NativeCallbackRejectsWrongStateAndCloses(bool complete)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var profile = new ClientProfile(new Uri("https://api.example.test"), "native-client",
            ["warehouse.read", "offline_access"], new Uri("http://127.0.0.1/probe/cb"), ClientCallbackKind.Native);
        var launched = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callback = NativeAuthorization.GetCode(profile, "expected-state", "synthetic-challenge", timeout.Token,
            uri => launched.TrySetResult(uri));
        var launch = await launched.Task.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token);
        var query = QueryHelpers.ParseQuery(launch.Query);
        Assert.Equal("native-client", query["client_id"].ToString());
        var redirect = new Uri(query["redirect_uri"].ToString());
        Assert.False(redirect.IsDefaultPort);
        Assert.Equal("127.0.0.1", redirect.Host);
        Assert.Equal("/probe/cb", redirect.AbsolutePath);
        using var http = new HttpClient();
        using var wrong = await http.GetAsync(redirect + "?state=wrong&code=fixture", timeout.Token);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.False(callback.IsCompleted);

        if (complete)
        {
            using var accepted = await http.GetAsync(redirect + "?state=expected-state&code=fixture", timeout.Token);
            Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
            Assert.Equal(("fixture", redirect.AbsoluteUri), await callback.WaitAsync(TimeSpan.FromSeconds(10), timeout.Token));
        }
        else
        {
            timeout.Cancel();
            await Assert.ThrowsAsync<NativeAuthorizationException>(async () => await callback);
        }

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(redirect, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ServiceUnavailableKeepsItsClassificationAndDiscardsTheOldRefresh()
    {
        var attempts = 0;
        var initial = new TokenSet("fixture-access", "fixture-refresh", TimeSpan.FromMinutes(5));
        var session = new RefreshSession(initial, _ =>
        {
            Interlocked.Increment(ref attempts);
            return Task.FromException<TokenSet>(new OAuthAuthorityUnavailableException());
        });
        await Assert.ThrowsAsync<OAuthAuthorityUnavailableException>(() => session.RefreshAccessTokenAsync(TestContext.Current.CancellationToken).AsTask());
        await Assert.ThrowsAsync<ReauthenticationRequiredException>(() => session.RefreshAccessTokenAsync(TestContext.Current.CancellationToken).AsTask());
        Assert.Equal(1, attempts);
    }

}
