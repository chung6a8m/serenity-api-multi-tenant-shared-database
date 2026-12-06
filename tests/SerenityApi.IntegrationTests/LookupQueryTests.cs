using SerenityApi.Lookups;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed class LookupQueryTests
{
    [Theory]
    [InlineData(null, null, null, null, 0, 50)]
    [InlineData("  ", 0, 0, null, 0, 50)]
    [InlineData("  Điều phối  ", 3, 501, "Điều phối", 3, 200)]
    [InlineData("text", int.MaxValue, 1, "text", int.MaxValue, 1)]
    public void NormalizesPagingAndSearch(string? search, int? skip, int? take, string? expectedSearch,
        int expectedSkip, int expectedTake)
    {
        Assert.Equal(new LookupQuery(expectedSearch, expectedSkip, expectedTake),
            LookupQuery.Normalize(search, skip, take, int.MaxValue, InvalidRequest));
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, -1)]
    [InlineData(int.MaxValue - 200, 1)]
    public void RejectsPagingOutsideTheSourceRange(int skip, int take)
    {
        Assert.Throws<Serenity.Services.ValidationError>(() =>
            LookupQuery.Normalize(null, skip, take, int.MaxValue - 201, InvalidRequest));
    }

    [Fact]
    public void AppliesTheSearchLimitBeforeTrimming()
    {
        Assert.Throws<Serenity.Services.ValidationError>(() =>
            LookupQuery.Normalize(new string(' ', 101), 0, 50, int.MaxValue, InvalidRequest));
    }

    private static Serenity.Services.ValidationError InvalidRequest() => new("InvalidRequest");
}
