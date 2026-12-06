using SerenityApi.Authentication;
using System.Net;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed class LoginSourceThrottleTests
{
    [Fact]
    public void LimitsOneSourceAcrossIpv4Representations()
    {
        using var throttle = new LoginSourceThrottle();
        var source = IPAddress.Parse("192.0.2.1");
        for (var attempt = 0; attempt < 300; attempt++)
            Assert.True(throttle.Attempt(source));

        Assert.False(throttle.Attempt(source));
        Assert.False(throttle.Attempt(source.MapToIPv6()));
        Assert.True(throttle.Attempt(IPAddress.Parse("192.0.2.2")));
    }
}
