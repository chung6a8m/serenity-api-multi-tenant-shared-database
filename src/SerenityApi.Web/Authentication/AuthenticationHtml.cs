using Microsoft.AspNetCore.Antiforgery;
using System.Text.Encodings.Web;

namespace SerenityApi.Authentication;

internal static class AuthenticationHtml
{
    public static string AntiforgeryInput(IAntiforgery antiforgery, HttpContext context)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        return HiddenInput(tokens.FormFieldName, tokens.RequestToken!);
    }

    public static string HiddenInput(string name, string value) =>
        $"""<input type="hidden" name="{HtmlEncoder.Default.Encode(name)}" value="{HtmlEncoder.Default.Encode(value)}">""";

    public static ContentResult Page(HttpResponse response, string title, string body,
        int statusCode = StatusCodes.Status200OK, Uri? consentRedirectUri = null)
    {
        var formAction = "'self'";
        // Chromium checks form-action again after the consent POST redirects.
        // OpenIddict enforces the registered URI, including its path.
        if (consentRedirectUri is
            {
                Scheme: "https" or "http",
                HostNameType: UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6
            })
        {
            var origin = new UriBuilder(consentRedirectUri.Scheme, consentRedirectUri.IdnHost, consentRedirectUri.Port)
                .Uri.GetLeftPart(UriPartial.Authority);
            formAction += " " + origin;
        }

        response.Headers.ContentSecurityPolicy = $"default-src 'none'; form-action {formAction}; frame-ancestors 'none'; base-uri 'none'";
        response.Headers["Referrer-Policy"] = "no-referrer";
        var encodedTitle = HtmlEncoder.Default.Encode(title);
        return new ContentResult
        {
            ContentType = "text/html; charset=utf-8",
            StatusCode = statusCode,
            Content = $"""
                <!doctype html>
                <html lang="en">
                <head>
                  <meta charset="utf-8">
                  <meta name="viewport" content="width=device-width, initial-scale=1">
                  <title>{encodedTitle}</title>
                </head>
                <body>
                  <main>
                    <h1>{encodedTitle}</h1>
                    {body}
                  </main>
                </body>
                </html>
                """
        };
    }
}
