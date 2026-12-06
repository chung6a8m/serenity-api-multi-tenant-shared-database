using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using Serenity;
using Serenity.Extensions;
using SerenityApi.AppServices;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MembershipGateBlocksLoginOldCookieConsentAndUnexchangedCode(bool requiresSetup)
    {
        var user = await CreateUser("membership-gate", allowRead: false);
        var subject = user.Id.ToString(CultureInfo.InvariantCulture);
        var signInPolicy = new FixtureSignInPolicy(subject);
        var setupRequirement = new FixtureSetupRequirement(subject);
        var cookieClock = new FixtureCookieClock();
        await using var host = fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IPasswordSignInPolicy>(signInPolicy);
            services.AddSingleton<IAccountSetupRequirement>(setupRequirement);
            services.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme,
                options => options.TimeProvider = cookieClock);
        }));
        var clientOptions = new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        };
        using var signedInBrowser = host.CreateClient(clientOptions);
        using var secondSession = host.CreateClient(clientOptions);
        using var freshBrowser = host.CreateClient(clientOptions);

        var firstRequest = AuthorizationRequest.Create();
        var codeIssuedBeforeDenial = await GrantCode(signedInBrowser, user, firstRequest);
        var pendingRequest = AuthorizationRequest.Create();
        using var pendingConsent = await signedInBrowser.GetAsync(pendingRequest.Path, Cancellation);
        var pendingForm = await ReadForm(pendingConsent);
        using var secondLoginPage = await secondSession.GetAsync(LoginPath, Cancellation);
        var secondLoginForm = await ReadForm(secondLoginPage);
        using var secondLogin = await SubmitLogin(secondSession, user, "", secondLoginForm[AntiforgeryField]);
        AssertBrowserSignedIn(secondLogin);

        setupRequirement.Required = requiresSetup;
        signInPolicy.Denied = !requiresSetup;
        cookieClock.Now += TimeSpan.FromMinutes(16);

        using var loginPage = await freshBrowser.GetAsync(LoginPath, Cancellation);
        var login = await ReadForm(loginPage);
        using var rejectedLogin = await SubmitLogin(freshBrowser, user, "", login[AntiforgeryField]);
        await AssertGenericLoginDenial(rejectedLogin);

        var silentRequest = AuthorizationRequest.Create();
        using var rejectedSilentAuthorization = await secondSession.GetAsync(
            QueryHelpers.AddQueryString(silentRequest.Path, "prompt", "none"), Cancellation);
        AssertLoginRequired(rejectedSilentAuthorization, silentRequest);
        Assert.False(IssuesAuthenticationCookie(rejectedSilentAuthorization));

        using var rejectedPasswordChange = await secondSession.GetAsync("/Account/ChangePassword", Cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, rejectedPasswordChange.StatusCode);
        Assert.False(IssuesAuthenticationCookie(rejectedPasswordChange));

        using var rejectedConsent = await SubmitConsent(signedInBrowser, pendingForm, pendingForm[AntiforgeryField]);
        AssertLoginRequired(rejectedConsent, pendingRequest);
        Assert.False(IssuesAuthenticationCookie(rejectedConsent));

        using var rejectedExchange = await ExchangeCode(freshBrowser, codeIssuedBeforeDenial, firstRequest.Verifier);
        Assert.Equal(HttpStatusCode.BadRequest, rejectedExchange.StatusCode);
        using var error = await ReadJson(rejectedExchange);
        Assert.Equal(OpenIddictConstants.Errors.InvalidGrant, error.RootElement.GetProperty("error").GetString());
        Assert.False(error.RootElement.TryGetProperty("access_token", out _));
        var store = await ReadStoreState(user.Id);
        Assert.Equal(1, store.AuthorizationsForUser);
        Assert.Equal(0, store.ValidAccessTokensForUser);

        setupRequirement.Required = false;
        signInPolicy.Denied = false;
        using var eligibleCookie = await secondSession.GetAsync(silentRequest.Path, Cancellation);
        Assert.Equal(HttpStatusCode.OK, eligibleCookie.StatusCode);
        Assert.True(IssuesAuthenticationCookie(eligibleCookie));
        await GrantAccessToken(freshBrowser, user);
    }

    [Fact]
    public async Task BrowserLoginDeniesUnknownInactiveAndWrongPasswordWithSameResponse()
    {
        var active = await CreateUser("membership-active", allowRead: false);
        var inactive = await CreateUser("membership-inactive", allowRead: false);
        await using (var connection = await OpenSql())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @id";
            command.Parameters.AddWithValue("@id", inactive.Id);
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Cancellation));
        }

        using var browser = fixture.CreateClient();
        using var loginPage = await browser.GetAsync(LoginPath, Cancellation);
        var form = await ReadForm(loginPage);
        var failures = new[]
        {
            active with { Username = $"unknown-{Guid.NewGuid():N}" },
            inactive,
            active with { Password = RandomProof() }
        };
        string? expectedBody = null;
        foreach (var candidate in failures)
        {
            using var failure = await SubmitLogin(browser, candidate, "", form[AntiforgeryField]);
            var page = await AssertGenericLoginDenial(failure);
            var publicBody = Regex.Replace(page, "name=\"__RequestVerificationToken\" value=\"[^\"]+\"",
                "name=\"__RequestVerificationToken\" value=\"\"");
            expectedBody ??= publicBody;
            Assert.Equal(expectedBody, publicBody);
        }

        using var accepted = await SubmitLogin(browser, active, "", form[AntiforgeryField]);
        AssertBrowserSignedIn(accepted);
    }

    [Fact]
    public async Task BrowserLoginThrottlesNormalizedAccountAfterFiftyFailures()
    {
        var limited = await CreateUser("membership-throttle", allowRead: false);
        var separate = await CreateUser("membership-unrelated", allowRead: false);
        using var browser = fixture.CreateClient();
        using var loginPage = await browser.GetAsync(LoginPath, Cancellation);
        var form = await ReadForm(loginPage);
        var csrf = form[AntiforgeryField];

        // Leave the last permitted slot for a correct password. A successful login resets the account limit.
        var wrongPassword = RandomProof();
        await FailLogins(browser, csrf, 49);
        using (var accepted = await SubmitLogin(browser, limited, "", csrf))
            AssertBrowserSignedIn(accepted);

        using var nextBrowser = fixture.CreateClient();
        using var nextPage = await nextBrowser.GetAsync(LoginPath, Cancellation);
        var nextForm = await ReadForm(nextPage);
        var nextCsrf = nextForm[AntiforgeryField];

        await FailLogins(nextBrowser, nextCsrf, 50);
        // SQL Server's fixture collation resolves this full-width initial letter to the same user.
        var alias = "ｓ" + limited.Username[1..];
        var credentials = fixture.Host.Services.GetRequiredService<UserCredentials>();
        Assert.Equal(limited.Id, credentials.FindByUsername(alias.ToUpperInvariant())?.UserId);
        using var throttledAlias = await SubmitLogin(nextBrowser, limited with { Username = alias }, "", nextCsrf);
        await AssertGenericLoginDenial(throttledAlias);
        using var nowThrottled = await SubmitLogin(nextBrowser, limited, "", nextCsrf);
        await AssertGenericLoginDenial(nowThrottled);
        using var otherAccount = await SubmitLogin(nextBrowser, separate, "", nextCsrf);
        AssertBrowserSignedIn(otherAccount);

        async Task FailLogins(HttpClient client, string token, int count)
        {
            for (var attempt = 0; attempt < count; attempt++)
            {
                var username = attempt % 2 == 0 ? limited.Username : $" {limited.Username.ToUpperInvariant()} ";
                var candidate = limited with { Username = username, Password = wrongPassword };
                using var failure = await SubmitLogin(client, candidate, "", token);
                await AssertGenericLoginDenial(failure);
            }
        }
    }

    [Fact]
    public async Task PasswordGrantRemainsUnsupportedWithValidLocalCredentials()
    {
        var user = await CreateUser("membership-password-grant", allowRead: false);
        using var browser = fixture.CreateClient();
        using var response = await PostForm(browser, TokenPath, new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["client_id"] = ClientId,
            ["username"] = user.Username,
            ["password"] = user.Password
        }, "scope", "warehouse.read");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var error = await ReadJson(response);
        Assert.Equal(OpenIddictConstants.Errors.UnsupportedGrantType, error.RootElement.GetProperty("error").GetString());
        Assert.False(error.RootElement.TryGetProperty("access_token", out _));
        Assert.Equal(0, (await ReadStoreState(user.Id)).AuthorizationsForUser);
    }

    [Theory]
    [InlineData("/Account/SignUp")]
    [InlineData("/Account/ForgotPassword")]
    [InlineData("/Account/ResetPassword")]
    [InlineData("/Administration/User/Index")]
    [InlineData("/Services/Administration/User/Create")]
    [InlineData("/Services/Administration/User/Update")]
    public async Task UnenabledMembershipRoutesRemainClosed(string route)
    {
        using var browser = fixture.CreateClient();
        using var get = await browser.GetAsync(route, Cancellation);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        using var post = await PostForm(browser, route, new Dictionary<string, string>(), AntiforgeryField, null);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
    }

    private static async Task<string> AssertGenericLoginDenial(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.False(response.Headers.Contains("Retry-After"));
        Assert.False(IssuesAuthenticationCookie(response));
        var page = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.Contains("<p role=\"alert\">Sign-in failed.</p>", page);
        return page;
    }

    private static void AssertBrowserSignedIn(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(IssuesAuthenticationCookie(response));
    }

    private static void AssertLoginRequired(HttpResponseMessage response, AuthorizationRequest request)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var redirect = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal(RedirectUri, redirect.GetLeftPart(UriPartial.Path));
        var returned = QueryHelpers.ParseQuery(redirect.Query);
        Assert.Equal(OpenIddictConstants.Errors.LoginRequired, returned["error"].ToString());
        Assert.Equal(request.State, returned["state"].ToString());
        Assert.False(returned.ContainsKey("code"));
    }

    private static bool IssuesAuthenticationCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) &&
        values.Any(value => value.StartsWith(".AspNetAuth=", StringComparison.Ordinal));

    private sealed class FixtureCookieClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FixtureSignInPolicy(string subject) : IPasswordSignInPolicy
    {
        public bool Denied { get; set; }

        public string? GetDenial(IUserDefinition user) =>
            Denied && user.Id == subject ? "Fixture password policy" : null;
    }

    private sealed class FixtureSetupRequirement(string subject) : IAccountSetupRequirement
    {
        public bool Required { get; set; }
        public int Order => 0;
        public string SetupUrl => "/Account/FixtureSetup";

        public bool IsRequired(ClaimsPrincipal user) =>
            Required && user.FindFirstValue(ClaimTypes.NameIdentifier) == subject;

        public string GetMessage(ITextLocalizer localizer) => "Fixture setup required";
    }
}
