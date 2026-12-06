using Microsoft.AspNetCore.HttpOverrides;
using System.Net;

namespace SerenityApi.Initialization;

internal sealed class IngressForwarding(IPAddress proxy, Uri origin)
{
    private static readonly object SourceKey = new();
    private readonly HostString authority = new(origin.Authority);

    internal static IngressForwarding? Read(IConfiguration configuration, bool managed)
    {
        var ingress = configuration.GetSection("Ingress");
        if (!ingress.GetValue<bool>("Enabled"))
            return null;

        if (!managed || configuration.GetValue<bool>("ForwardedHeaders_Enabled"))
            throw new InvalidOperationException("Explicit ingress requires the managed host profile and exclusive forwarding configuration.");

        if (!TryReadAddress(ingress["TrustedProxy"], out var address))
            throw new InvalidOperationException("Ingress requires one exact trusted proxy IP address.");

        if (!Uri.TryCreate(ingress["PublicOrigin"], UriKind.Absolute, out var origin) ||
            origin.Scheme != Uri.UriSchemeHttps || origin.Host.Length == 0 ||
            origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0 ||
            origin.UserInfo.Length != 0)
            throw new InvalidOperationException("Ingress requires an HTTPS public origin without a path, query or fragment.");

        return new IngressForwarding(address, origin);
    }

    internal void Use(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var peer = context.Connection.RemoteIpAddress;
            var headers = context.Request.Headers;
            if (peer is null || !proxy.Equals(Normalize(peer)) ||
                !TryReadAddress(headers["X-Forwarded-For"].ToString(), out var source) ||
                !string.Equals(headers["X-Forwarded-Proto"].ToString(), Uri.UriSchemeHttps, StringComparison.Ordinal) ||
                !string.Equals(headers["X-Forwarded-Host"].ToString(), authority.Value, StringComparison.OrdinalIgnoreCase))
            {
                Reject(context);
                return;
            }

            context.Items[SourceKey] = source;
            await next(context);
        });

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto |
                ForwardedHeaders.XForwardedHost,
            ForwardLimit = 1,
            RequireHeaderSymmetry = true
        };
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(proxy);
        options.AllowedHosts.Add(origin.Host);
        app.UseForwardedHeaders(options);

        app.Use(async (context, next) =>
        {
            var source = context.Connection.RemoteIpAddress;
            if (source is null || !Equals(Normalize(source), context.Items[SourceKey]) ||
                !context.Request.IsHttps || !context.Request.Host.Equals(authority))
            {
                Reject(context);
                return;
            }

            await next(context);
        });
    }

    private static bool TryReadAddress(string? value, out IPAddress address)
    {
        address = IPAddress.None;
        if (!IPAddress.TryParse(value, out var parsed))
            return false;

        address = Normalize(parsed);
        return !address.Equals(IPAddress.Any) && !address.Equals(IPAddress.IPv6Any) && !address.Equals(IPAddress.None);
    }

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static void Reject(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
    }
}
