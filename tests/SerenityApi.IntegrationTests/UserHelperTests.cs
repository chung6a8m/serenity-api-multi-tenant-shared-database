using SerenityApi.Administration;
using Xunit;

namespace SerenityApi.IntegrationTests;

public class UserHelperTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("alice!", false)]
    [InlineData("ali!ce", false)]
    [InlineData("1alice", false)]
    [InlineData("a", true)]
    [InlineData("alice_1@example-domain.test", true)]
    public void IsValidUsernameChecksEveryCharacter(string? name, bool expected)
    {
        Assert.Equal(expected, UserHelper.IsValidUsername(name));
    }
}
