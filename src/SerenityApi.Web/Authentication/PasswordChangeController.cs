using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using SerenityApi.AppServices;
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace SerenityApi.Authentication;

[Authorize(AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class PasswordChangeController(
    AccountSignInGate signInGate,
    UserCredentials credentials,
    IAntiforgery antiforgery) : Controller
{
    private const string CookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;

    [HttpGet("/Account/ChangePassword")]
    public async Task<IActionResult> ChangePassword(CancellationToken cancellationToken)
    {
        var principal = await ResolveCookieAsync(cancellationToken);
        return principal is null ? StatusCode(StatusCodes.Status403Forbidden) : PasswordForm();
    }

    [HttpPost("/Account/ChangePassword")]
    public async Task<IActionResult> ChangePassword([FromForm] string? currentPassword,
        [FromForm] string? newPassword, [FromForm] string? confirmPassword, CancellationToken cancellationToken)
    {
        var principal = await ResolveCookieAsync(cancellationToken);
        if (principal is null ||
            !AccountRevision.TryReadSubject(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            !AccountRevision.TryRead(principal, out var revision))
            return StatusCode(StatusCodes.Status403Forbidden);

        if (string.IsNullOrEmpty(currentPassword) || string.IsNullOrEmpty(newPassword) ||
            !string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
            return PasswordForm(failed: true);

        try
        {
            if (!credentials.ChangePassword(userId, currentPassword, newPassword, revision))
                return PasswordForm(failed: true);
        }
        catch (ValidationError)
        {
            return PasswordForm(failed: true);
        }

        await HttpContext.SignOutAsync(CookieScheme);
        var login = HtmlEncoder.Default.Encode(Request.PathBase.Add("/Account/Login").ToUriComponent());
        return AuthenticationHtml.Page(Response, "Password changed", $"""
            <p><a href="{login}">Sign in with your new password</a>.</p>
            """);
    }

    private async ValueTask<ClaimsPrincipal?> ResolveCookieAsync(CancellationToken cancellationToken) =>
        await signInGate.ResolveCookieAsync((await HttpContext.AuthenticateAsync(CookieScheme)).Principal, cancellationToken);

    private ContentResult PasswordForm(bool failed = false)
    {
        var action = HtmlEncoder.Default.Encode(Request.PathBase.Add(Request.Path).ToUriComponent());
        var token = AuthenticationHtml.AntiforgeryInput(antiforgery, HttpContext);
        var error = failed ? """<p role="alert">Password change failed.</p>""" : "";
        return AuthenticationHtml.Page(Response, "Change password", $"""
            {error}
            <form action="{action}" method="post">
              {token}
              <p><label>Current password <input type="password" name="CurrentPassword" autocomplete="current-password" required></label></p>
              <p><label>New password <input type="password" name="NewPassword" autocomplete="new-password" required></label></p>
              <p><label>Confirm new password <input type="password" name="ConfirmPassword" autocomplete="new-password" required></label></p>
              <button type="submit">Change password</button>
            </form>
            """, failed ? StatusCodes.Status400BadRequest : StatusCodes.Status200OK);
    }
}
