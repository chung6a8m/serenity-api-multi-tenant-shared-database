using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using SerenityApi.Sdk;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Xunit;

namespace SerenityApi.SdkTests;

public sealed class TransportIsolationTests
{
    [Theory]
    [InlineData("http://example.test")]
    [InlineData("http://localhost")]
    [InlineData("http://127.0.0.1")]
    public void RejectsPlainHttpBeforeRequestingABearer(string address)
    {
        var error = Assert.Throws<ArgumentException>("baseAddress", () =>
            new ApiTransport(new Uri(address), _ => throw new InvalidOperationException("Bearer provider must not run.")));
        Assert.Contains("HTTPS", error.Message);
    }

    [Theory]
    [InlineData(302)]
    [InlineData(307)]
    [InlineData(308)]
    public async Task CommandDoesNotFollowRedirectOrSendCookies(int status)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        // Import the private key so the Windows TLS provider can use it for the listener.
        using var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pfx), null);

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, endpoint => endpoint.UseHttps(certificate)));
        await using var app = builder.Build();
        var arrivals = 0;
        var redirects = 0;
        var cookies = new List<string>();
        app.MapPost("/command", (HttpContext context) =>
        {
            cookies.Add(context.Request.Headers.Cookie.ToString());
            Interlocked.Increment(ref arrivals);
            context.Response.Headers.Location = "/redirect-target";
            context.Response.Headers.SetCookie = "session=from-response; Secure; Path=/";
            return Results.StatusCode(status);
        });
        app.Map("/redirect-target", () =>
        {
            Interlocked.Increment(ref redirects);
            return Results.Json(new { });
        });
        await app.StartAsync(cancellationToken);

        var origin = new Uri(Assert.Single(app.Urls));
        using var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, presented, _, _) =>
                certificate.Thumbprint == presented?.Thumbprint,
        };
        handler.CookieContainer.Add(origin, new Cookie("session", "preloaded") { Secure = true, Path = "/" });
        using var transport = new ApiTransport(
            ApiTransport.CreateClient(origin, timeout: null, handler), _ => ValueTask.FromResult("fixture-access"));
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var error = await Assert.ThrowsAsync<ApiError>(() =>
                transport.SendAsync<object>("POST", "/command", new { Value = "fixture" }, cancellationToken));
            Assert.Equal(status, (int)error.Status);
        }

        Assert.Equal(2, Volatile.Read(ref arrivals));
        Assert.Equal(0, Volatile.Read(ref redirects));
        Assert.Equal(new[] { "", "" }, cookies);
    }
}
