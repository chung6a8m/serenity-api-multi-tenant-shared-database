using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace SerenityApi.Authentication;

[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class BrowserLogoutController(AccountSignInGate signInGate, SessionService sessions,
    IAntiforgery antiforgery) : Controller
{
    private const string CookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;

    [HttpGet("/Account/Logout")]
    public async Task<IActionResult> Confirm(CancellationToken cancellationToken)
    {
        var cookie = await HttpContext.AuthenticateAsync(CookieScheme);
        if (await signInGate.ResolveCookieAsync(cookie.Principal, cancellationToken) is null)
            return Challenge(CookieScheme);

        var action = HtmlEncoder.Default.Encode(Request.PathBase.Add(Request.Path).ToUriComponent());
        var token = AuthenticationHtml.AntiforgeryInput(antiforgery, HttpContext);
        return AuthenticationHtml.Page(Response, "Sign out", $"""
            <form action="{action}" method="post">
              {token}
              <button type="submit">Sign out</button>
            </form>
            """);
    }

    [HttpPost("/Account/Logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var cookie = await HttpContext.AuthenticateAsync(CookieScheme);
        var user = await signInGate.ResolveCookieAsync(cookie.Principal, cancellationToken);
        if (user?.FindFirstValue(ClaimTypes.NameIdentifier) is not { } subject ||
            !BrowserLogin.TryRead(cookie.Principal, out var login))
            return Challenge(CookieScheme);

        await sessions.EndBrowserLoginAsync(login, subject, cancellationToken);
        await HttpContext.SignOutAsync(CookieScheme);
        return LocalRedirect(Request.PathBase.Add("/Account/Login").ToUriComponent());
    }
}
