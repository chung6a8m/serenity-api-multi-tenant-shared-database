using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Serenity.Extensions;
using System.Globalization;
using System.Net;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

public sealed partial class RefreshLifecycleTests
{
    [Fact]
    public async Task NativeEndAllCallsTheSqlBridgeExceptOnReplacement()
    {
        fixture.Clock.Reset();
        var user = await CreateUser(fixture, "native-bridge", allowRead: true);
        var subject = user.Id.ToString(CultureInfo.InvariantCulture);
        var first = await SignIn(user);
        var second = await SignIn(user);
        using var client = fixture.CreateClient();
        using var services = fixture.Host.Services.CreateScope();
        var store = new NativeSessionFixture();
        store.Create(new AccountSession { SessionId = "native-first", UserId = subject });
        store.Create(new AccountSession { SessionId = "native-second", UserId = subject });
        var manager = new AccountSessionManager(services.ServiceProvider.GetRequiredService<IOptionsMonitor<AccountSessionOptions>>(),
            services.ServiceProvider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>(),
            services.ServiceProvider.GetServices<IAccountTokenRevoker>(), store, timeProvider: fixture.Clock);

        Assert.True(manager.End(subject, "native-first", AccountSessionEndReason.SignedOut));
        await AssertApiStatus(client, first.AccessToken, HttpStatusCode.OK);

        Assert.Equal(0, manager.EndAll(subject, AccountSessionEndReason.Replaced, exceptSessionId: "native-second"));
        await AssertApiStatus(client, first.AccessToken, HttpStatusCode.OK);
        await AssertApiStatus(client, second.AccessToken, HttpStatusCode.OK);

        Assert.Equal(0, manager.EndAll(subject, AccountSessionEndReason.RevokedByUser, exceptSessionId: "native-second"));
        Assert.Null(store.Get("native-second")!.EndedDate);
        await AssertApiStatus(client, first.AccessToken, HttpStatusCode.Unauthorized);
        await AssertApiStatus(client, second.AccessToken, HttpStatusCode.Unauthorized);
        await AssertRefreshRejected(client, second.RefreshToken);
    }

    private sealed class NativeSessionFixture : IAccountSessionStore
    {
        private readonly Dictionary<string, AccountSession> sessions = new();

        public void Create(AccountSession session) => sessions.Add(session.SessionId, session);

        public AccountSession? Get(string sessionId) => sessions.GetValueOrDefault(sessionId);

        public bool End(string sessionId, AccountSessionEndReason reason, DateTime endedDate)
        {
            if (Get(sessionId) is not { EndedDate: null } session)
                return false;
            session.EndedDate = endedDate;
            session.EndReason = reason;
            return true;
        }

        public int EndAll(string userId, AccountSessionEndReason reason, DateTime endedDate, string? exceptSessionId) =>
            sessions.Values.Where(session => session.UserId == userId && session.SessionId != exceptSessionId)
                .Count(session => End(session.SessionId, reason, endedDate));

        public void Touch(string sessionId, DateTime lastSeen, string? ipAddress) => throw new NotSupportedException();

        public List<AccountSession> ListActive(string userId, DateTime seenSince) => throw new NotSupportedException();
    }
}
