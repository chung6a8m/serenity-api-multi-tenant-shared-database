using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using SerenityApi.Authentication;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class RefreshLifecycleTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExpiredFamilyRequiresFreshBrowserLoginEvenWithAValidCookie(bool absolute)
    {
        fixture.Clock.Reset();
        var user = await CreateUser(fixture, absolute ? "absolute-browser" : "idle-browser", allowRead: true);
        await using var host = CreateSlidingCookieHost();
        using var browser = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });
        using var tokenClient = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = browser.BaseAddress!,
            HandleCookies = false
        });

        var initial = NewBrowserRequest();
        var initialCode = await GrantCode(browser, user, initial);
        using var original = await ExchangeCode(tokenClient, initialCode, initial.Verifier, ClientId, Callback);
        var tokens = await ReadTokenPair(original);
        var originalFamily = await ReadFamily(user);

        if (absolute)
        {
            for (var day = 6; day <= 24; day += 6)
            {
                fixture.Clock.Advance(TimeSpan.FromDays(6));
                tokens = await Rotate(tokenClient, tokens.RefreshToken);
                using var renewed = await browser.GetAsync("/Account/ChangePassword", Cancellation);
                Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
                Assert.True(renewed.Headers.Contains("Set-Cookie"));
            }
        }

        fixture.Clock.Advance(TimeSpan.FromDays(absolute ? 6 : 7) - TimeSpan.FromSeconds(1));
        var inFlight = NewBrowserRequest();
        using var consentPage = await browser.GetAsync(inFlight.Path, Cancellation);
        var consentForm = await ReadForm(consentPage);
        using var consent = await SubmitConsent(browser, consentForm, consentForm["__RequestVerificationToken"]);
        var beforeDeadlineCode = ReadAuthorizationCode(consent, inFlight);
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));

        using var passwordPage = await browser.GetAsync("/Account/ChangePassword", Cancellation);
        Assert.Equal(absolute ? HttpStatusCode.Forbidden : HttpStatusCode.OK, passwordPage.StatusCode);
        if (absolute)
            Assert.DoesNotContain(passwordPage.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [],
                cookie => cookie.StartsWith(".AspNetAuth=", StringComparison.Ordinal));

        var withoutPrompt = NewBrowserRequest();
        await GetLoginUrl(browser, withoutPrompt);

        using var staleConsent = await SubmitConsent(browser, consentForm, consentForm["__RequestVerificationToken"]);
        AssertLoginRequired(staleConsent, inFlight);
        using var silent = await browser.GetAsync(QueryHelpers.AddQueryString(withoutPrompt.Path, "prompt", "none"),
            Cancellation);
        AssertLoginRequired(silent, withoutPrompt);

        using var oldCode = await ExchangeCode(tokenClient, beforeDeadlineCode, inFlight.Verifier, ClientId, Callback);
        await AssertGrantError(oldCode);
        Assert.Equal(originalFamily.Id, (await ReadFamily(user)).Id);

        var freshCode = await GrantCode(browser, user, withoutPrompt);
        using var fresh = await ExchangeCode(tokenClient, freshCode, withoutPrompt.Verifier, ClientId, Callback);
        var reauthenticated = await ReadTokenPair(fresh);
        await AssertApiStatus(tokenClient, reauthenticated.AccessToken, HttpStatusCode.OK);
    }

    [Fact]
    public async Task PersistedBrowserLoginDeadlineBlocksAnOtherwiseCurrentCookieAndCode()
    {
        fixture.Clock.Reset();
        var user = await CreateUser(fixture, "sql-browser-deadline", allowRead: true);
        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        await SignInBrowser(browser, api, user);

        var pending = NewBrowserRequest();
        var pendingCode = await ConsentForExistingLogin(browser, pending);
        var familyId = (await ReadFamily(user)).Id;
        await using (var scope = fixture.Host.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            var loginId = await database.TokenFamilies.Where(family => family.Id == familyId)
                .Select(family => family.BrowserLoginId).SingleAsync(Cancellation);
            var deadline = fixture.Clock.GetUtcNow();
            Assert.Equal(1, await database.BrowserLoginSessions.Where(session => session.Id == loginId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.AbsoluteExpiresAt, deadline), Cancellation));
        }

        using var passwordPage = await browser.GetAsync("/Account/ChangePassword", Cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, passwordPage.StatusCode);
        await GetLoginUrl(browser, NewBrowserRequest());
        using var staleCode = await ExchangeCode(api, pendingCode, pending.Verifier, ClientId, Callback);
        await AssertGrantError(staleCode);
    }

    [Fact]
    public async Task FamilyIssuedOnDay29CannotOutliveTheOriginalInteractiveLogin()
    {
        fixture.Clock.Reset();
        var loginAt = fixture.Clock.GetUtcNow();
        var user = await CreateUser(fixture, "same-browser-cycle", allowRead: true);
        await using var host = CreateSlidingCookieHost();
        using var browser = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });
        using var tokenClient = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = browser.BaseAddress!,
            HandleCookies = false
        });

        var firstRequest = NewBrowserRequest();
        var firstCode = await GrantCode(browser, user, firstRequest);
        using var first = await ExchangeCode(tokenClient, firstCode, firstRequest.Verifier, ClientId, Callback);
        var firstTokens = await ReadTokenPair(first);
        for (var rotation = 0; rotation < 4; rotation++)
        {
            fixture.Clock.Advance(TimeSpan.FromDays(6));
            firstTokens = await Rotate(tokenClient, firstTokens.RefreshToken);
            using var renewal = await browser.GetAsync("/Account/ChangePassword", Cancellation);
            Assert.Equal(HttpStatusCode.OK, renewal.StatusCode);
            Assert.True(renewal.Headers.Contains("Set-Cookie"));
        }

        fixture.Clock.Advance(TimeSpan.FromDays(5));
        var secondRequest = NewBrowserRequest();
        using var page = await browser.GetAsync(secondRequest.Path, Cancellation);
        var form = await ReadForm(page);
        using var consent = await SubmitConsent(browser, form, form["__RequestVerificationToken"]);
        var secondCode = ReadAuthorizationCode(consent, secondRequest);
        using var second = await ExchangeCode(tokenClient, secondCode, secondRequest.Verifier, ClientId, Callback);
        var secondTokens = await ReadTokenPair(second);

        fixture.Clock.Advance(TimeSpan.FromDays(1) - TimeSpan.FromMinutes(2));
        secondTokens = await Rotate(tokenClient, secondTokens.RefreshToken);
        await AssertApiStatus(tokenClient, secondTokens.AccessToken, HttpStatusCode.OK);

        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        await AssertApiStatus(tokenClient, secondTokens.AccessToken, HttpStatusCode.Unauthorized);
        await AssertRefreshRejected(tokenClient, secondTokens.RefreshToken);
        await GetLoginUrl(browser, NewBrowserRequest());

        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var subject = user.Id.ToString(CultureInfo.InvariantCulture);
        var families = await database.TokenFamilies.Where(family => family.Subject == subject)
            .OrderBy(family => family.CreatedAt)
            .Select(family => new { family.BrowserLoginId, family.CreatedAt, family.AbsoluteExpiresAt, family.IdleExpiresAt })
            .ToListAsync(Cancellation);
        Assert.Equal(2, families.Count);
        Assert.NotNull(families[0].BrowserLoginId);
        Assert.Equal(families[0].BrowserLoginId, families[1].BrowserLoginId);
        Assert.Equal(loginAt.AddDays(29), families[1].CreatedAt);
        Assert.All(families, family => Assert.Equal(loginAt.AddDays(30), family.AbsoluteExpiresAt));
        Assert.Equal(families[1].AbsoluteExpiresAt, families[1].IdleExpiresAt);
    }

    private WebApplicationFactory<Program> CreateSlidingCookieHost() =>
        fixture.Host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme,
                options => options.ExpireTimeSpan = TimeSpan.FromDays(10))));

    private static AuthorizationRequest NewBrowserRequest() => AuthorizationRequest.Create(
        clientId: ClientId, redirectUri: Callback, scope: "warehouse.read offline_access");

    private static void AssertLoginRequired(HttpResponseMessage response, AuthorizationRequest request)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var callback = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal(request.RedirectUri, callback.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(callback.Query);
        Assert.True(string.Equals(request.State, query["state"], StringComparison.Ordinal),
            "The login_required callback did not preserve state.");
        Assert.Equal("login_required", query["error"].ToString());
        Assert.False(query.ContainsKey("code"));
    }
}
