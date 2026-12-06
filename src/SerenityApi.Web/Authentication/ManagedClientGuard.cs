using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Cors.Infrastructure;
using SerenityApi.Initialization;
using Microsoft.Net.Http.Headers;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using System.Globalization;
using System.Security.Claims;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace SerenityApi.Authentication;

internal static class ManagedClientGuard
{
    internal const string GenerationClaim = "sapi_client_generation";
    private static readonly object AuthorizationSnapshotKey = new();
    private static readonly object CorsSnapshotKey = new();

    internal static bool TryReadGeneration(ClaimsPrincipal principal, out long generation) =>
        long.TryParse(principal.GetClaim(GenerationClaim), NumberStyles.None, CultureInfo.InvariantCulture, out generation) &&
        generation > 0;

    internal static void Bind(ClaimsIdentity identity, ManagedClientSnapshot snapshot) =>
        identity.SetClaim(GenerationClaim, snapshot.Generation.ToString(CultureInfo.InvariantCulture));

    internal static ManagedClientSnapshot? AuthorizationSnapshot(HttpContext context) =>
        context.Items[AuthorizationSnapshotKey] as ManagedClientSnapshot;

    internal static bool ScopesAllowed(ManagedClientSnapshot snapshot, IEnumerable<string> scopes) =>
        scopes.All(scope => scope == Scopes.OpenId ||
            (scope == Scopes.OfflineAccess && snapshot.Policy.AllowRefresh) ||
            snapshot.Policy.AllowedScopes.Contains(scope, StringComparer.Ordinal));

    internal static async ValueTask ValidateAuthorizationAsync(ValidateAuthorizationRequestContext context)
    {
        var http = context.Transaction.GetHttpRequest()!.HttpContext;
        var registry = http.RequestServices.GetRequiredService<IManagedClientRegistry>();
        var current = await registry.GetCurrentAsync(context.ClientId, context.CancellationToken);
        if (current is null)
        {
            context.Reject(Errors.UnauthorizedClient);
            return;
        }
        if (!MatchesRedirect(current.Policy, context.Request.RedirectUri))
        {
            context.Reject(Errors.InvalidRequest);
            return;
        }
        if (!ScopesAllowed(current, context.Request.GetScopes()))
        {
            context.Reject(Errors.InvalidScope);
            return;
        }
        http.Items[AuthorizationSnapshotKey] = current;
    }

    internal static bool MatchesRedirect(ManagedClientRegistration policy, string? redirect)
    {
        if (!policy.Native)
            return redirect is null ? policy.RedirectUris.Length == 1 : policy.RedirectUris.Contains(redirect, StringComparer.Ordinal);

        // OpenIddict 7.10.1 accepts an exact registered URI and normalizes the path for the
        // native port exception. Constrain native requests to the literal URI plus a port.
        if (redirect is null || !Uri.TryCreate(redirect, UriKind.Absolute, out var uri) ||
            uri.IsDefaultPort || uri.Host is not ("127.0.0.1" or "[::1]"))
            return false;
        var prefix = "http://" + uri.Host + ":" + uri.Port.ToString(CultureInfo.InvariantCulture);
        return redirect.StartsWith(prefix + "/", StringComparison.Ordinal) &&
            policy.RedirectUris.Contains("http://" + uri.Host + redirect[prefix.Length..], StringComparer.Ordinal);
    }

    internal static async ValueTask ValidateTokenRequestAsync(ValidateTokenRequestContext context)
    {
        var http = context.Transaction.GetHttpRequest()!.HttpContext;
        var registry = http.RequestServices.GetRequiredService<IManagedClientRegistry>();
        var current = await registry.GetCurrentAsync(context.ClientId, context.CancellationToken);
        if (current is null)
        {
            context.Reject(Errors.InvalidClient);
            return;
        }
        if ((context.Request.IsRefreshTokenGrantType() && !current.Policy.AllowRefresh) ||
            !ScopesAllowed(current, context.Request.GetScopes()))
        {
            context.Reject(Errors.InvalidScope);
            return;
        }

        SetCorsSnapshot(http, current);
    }

    internal static void SetCorsSnapshot(HttpContext? context, ManagedClientSnapshot snapshot)
    {
        if (context is not null)
            context.Items[CorsSnapshotKey] = snapshot;
    }

    internal static async Task CorsAsync(HttpContext context, RequestDelegate next)
    {
        var isToken = context.Request.Path.Equals("/connect/token", StringComparison.OrdinalIgnoreCase);
        var api = ApiHttpBoundary.AppliesTo(context);
        if ((!isToken && !api) || !context.Request.Headers.ContainsKey(HeaderNames.Origin))
        {
            await next(context);
            return;
        }

        var endpoint = context.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<IEnableCorsAttribute>() is null ||
            (HttpMethods.IsOptions(context.Request.Method) &&
                !context.Request.Headers.ContainsKey(HeaderNames.AccessControlRequestMethod)))
        {
            await next(context);
            return;
        }

        var cors = context.RequestServices.GetRequiredService<ICorsService>();
        CorsPolicy BuildPolicy(string[] origins) => new CorsPolicyBuilder()
            .WithOrigins(origins)
            .WithMethods(isToken ? [HttpMethods.Post] :
                endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Where(method => method != "OPTIONS").ToArray()
                    ?? [HttpMethods.Get, HttpMethods.Post])
            .WithHeaders(HeaderNames.Authorization, HeaderNames.ContentType)
            .WithExposedHeaders(HeaderNames.WWWAuthenticate, HeaderNames.RetryAfter)
            .Build();

        if (HttpMethods.IsOptions(context.Request.Method))
        {
            var registry = context.RequestServices.GetRequiredService<ManagedClientRegistry>();
            var origins = await SecurityAuthorityUnavailableException.ReadAsync(
                () => registry.GetBrowserOriginsAsync(context.RequestAborted));
            var result = cors.EvaluatePolicy(context, BuildPolicy(origins));
            result.VaryByOrigin = true;
            cors.ApplyResult(result, context.Response);
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            return;
        }

        context.Response.OnStarting(() =>
        {
            context.Response.Headers.AppendCommaSeparatedValues(HeaderNames.Vary, HeaderNames.Origin);
            if (context.Items[CorsSnapshotKey] is ManagedClientSnapshot snapshot)
                cors.ApplyResult(cors.EvaluatePolicy(context, BuildPolicy(snapshot.Policy.BrowserOrigins)), context.Response);
            return Task.CompletedTask;
        });
        await next(context);
    }
}
