using System.Buffers.Text;
using System.Diagnostics;
using System.ComponentModel;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Duende.IdentityModel.Client;
using Microsoft.AspNetCore.WebUtilities;
using SerenityApi.Sdk;

namespace SerenityApi.DotnetProbe;

internal sealed class NativeAuthorizationException(string message) : Exception(message);

internal static class NativeAuthorization
{
    internal static ClientProfile ReadProfile(Uri authority, bool write)
    {
        var clientId = Environment.GetEnvironmentVariable("SAPI_PROBE_CLIENT_ID");
        var redirect = Environment.GetEnvironmentVariable("SAPI_PROBE_REDIRECT_URI");
        var scopes = Environment.GetEnvironmentVariable("SAPI_PROBE_SCOPES");
        if (clientId is not null || redirect is not null || scopes is not null)
        {
            if (clientId is null || scopes is null || !Uri.TryCreate(redirect, UriKind.Absolute, out var callback))
                throw new ArgumentException("Configure client ID, scopes and loopback callback together.");
            return new(authority, clientId, scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries),
                callback, ClientCallbackKind.Native);
        }

        return DevelopmentProfile(authority, write);
    }

    internal static ClientProfile DevelopmentProfile(Uri authority, bool write) =>
        new(authority, "sapi-dotnet-probe",
            write ? ["warehouse.read", "warehouse.write", "offline_access"] : ["warehouse.read", "offline_access"],
            new Uri("http://127.0.0.1:4174/callback"), ClientCallbackKind.DevelopmentLoopback);

    internal static bool UsesPrivateBrowserPipe =>
        Environment.GetEnvironmentVariable("SAPI_PROBE_BROWSER_STDIO") == "1" && Console.IsOutputRedirected;

    internal static HttpClient CreateClient(Uri authority) =>
        new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = authority,
            Timeout = TimeSpan.FromSeconds(10)
        };

    internal static async Task<TokenSet> SignInAsync(HttpClient http, ClientProfile profile, Guid? tenantId = null)
    {
        using var callbackTimeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var state = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var verifier = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var (code, redirect) = await GetCode(profile, state, challenge, callbackTimeout.Token, tenantId: tenantId);

        return ReadTokenSet(await http.RequestAuthorizationCodeTokenAsync(new AuthorizationCodeTokenRequest
        {
            Address = new Uri(profile.Authority, "/connect/token").AbsoluteUri,
            ClientId = profile.ClientId,
            ClientCredentialStyle = ClientCredentialStyle.PostBody,
            Code = code,
            CodeVerifier = verifier,
            RedirectUri = redirect
        }));
    }

    internal static async Task<TokenSet> RotateAsync(HttpClient http, ClientProfile profile, string previous,
        WindowsRefreshTokenStore? store)
    {
        // Once sent, this refresh credential may be consumed even if no response arrives.
        store?.Clear();
        var replacement = ReadTokenSet(await http.RequestRefreshTokenAsync(new RefreshTokenRequest
        {
            Address = new Uri(profile.Authority, "/connect/token").AbsoluteUri,
            ClientId = profile.ClientId,
            ClientCredentialStyle = ClientCredentialStyle.PostBody,
            RefreshToken = previous
        }));
        if (string.Equals(previous, replacement.RefreshToken, StringComparison.Ordinal))
            throw new ReauthenticationRequiredException();
        store?.Save(replacement.RefreshToken);
        return replacement;
    }

    internal static async Task<(string Code, string Redirect)> GetCode(ClientProfile profile, string state,
        string challenge, CancellationToken cancellationToken, Action<Uri>? openBrowser = null, Guid? tenantId = null)
    {
        var accepted = 0;
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var callback = profile.RedirectUri;
        var address = callback.Host == "[::1]" ? IPAddress.IPv6Loopback : IPAddress.Loopback;
        var port = profile.CallbackKind == ClientCallbackKind.Native ? 0 : callback.Port;
        builder.WebHost.ConfigureKestrel(options => options.Listen(address, port));
        Uri? redirect = null;
        await using var app = builder.Build();
        app.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (redirect is null || context.Request.Host.Value != redirect.Authority)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            await next(context);
        });
        app.MapGet(callback.AbsolutePath, (HttpContext context) =>
        {
            var rawTarget = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestFeature>()?.RawTarget;
            if (rawTarget?.Split('?', 2)[0] != callback.AbsolutePath)
                return Results.NotFound();
            var query = context.Request.Query;
            if (query["state"].Count != 1 || !string.Equals(query["state"][0], state, StringComparison.Ordinal))
                return Results.BadRequest("Authorization callback state did not match.");

            if (Interlocked.Exchange(ref accepted, 1) != 0)
                return Results.BadRequest("Authorization callback already received.");

            var response = new AuthorizeResponse(context.Request.QueryString.Value!);
            if (response.IsError || query["code"].Count != 1 || string.IsNullOrEmpty(response.Code))
            {
                context.Response.OnCompleted(() =>
                {
                    received.TrySetException(new ReauthenticationRequiredException());
                    return Task.CompletedTask;
                });
                return Results.Text("Authorization callback received. Return to the .NET probe.");
            }

            context.Response.OnCompleted(() =>
            {
                received.TrySetResult(response.Code);
                return Task.CompletedTask;
            });
            return Results.Text("Authorization callback received. Return to the .NET probe.");
        });
        try
        {
            await app.StartAsync(cancellationToken);
        }
        catch (IOException)
        {
            throw new NativeAuthorizationException("Could not open the registered loopback callback. Enter signin to try again.");
        }

        redirect = new UriBuilder(callback) { Port = new Uri(app.Urls.Single()).Port }.Uri;
        var authorize = new RequestUrl(new Uri(profile.Authority, "/connect/authorize").AbsoluteUri).CreateAuthorizeUrl(
            clientId: profile.ClientId, responseType: "code", scope: string.Join(' ', profile.Scopes), redirectUri: redirect.AbsoluteUri,
            state: state, codeChallenge: challenge, codeChallengeMethod: "S256", prompt: "login");
        if (tenantId is { } selected)
            authorize = QueryHelpers.AddQueryString(authorize, "tenant_id", selected.ToString("D"));
        if (openBrowser is not null)
        {
            openBrowser(new Uri(authorize));
        }
        else if (UsesPrivateBrowserPipe)
        {
            // The E2E driver consumes this launch URI on a private pipe and never writes it to evidence.
            Console.WriteLine($"AUTHORIZE {authorize}");
        }
        else
        {
            Console.WriteLine("Sign in using the synthetic account for this probe mode, then grant access.");
            try
            {
                using var browser = Process.Start(new ProcessStartInfo(authorize) { UseShellExecute = true });
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException)
            {
                throw new NativeAuthorizationException("Could not open the system browser. Check your browser settings and enter signin.");
            }
        }
        try
        {
            return (await received.Task.WaitAsync(cancellationToken), redirect.AbsoluteUri);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new NativeAuthorizationException("Browser sign-in timed out. Enter signin to start again.");
        }
    }

    private static TokenSet ReadTokenSet(TokenResponse response)
    {
        if (response.HttpStatusCode == HttpStatusCode.ServiceUnavailable)
            throw new OAuthAuthorityUnavailableException();
        if (response.IsError || !string.Equals(response.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrEmpty(response.AccessToken) || string.IsNullOrEmpty(response.RefreshToken) ||
            response.ExpiresIn <= 0)
            throw new ReauthenticationRequiredException();
        return new TokenSet(response.AccessToken, response.RefreshToken, TimeSpan.FromSeconds(response.ExpiresIn));
    }
}
