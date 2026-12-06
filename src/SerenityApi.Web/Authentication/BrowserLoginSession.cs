namespace SerenityApi.Authentication;

internal sealed class BrowserLoginSession
{
    public Guid Id { get; init; }
    public DateTimeOffset AbsoluteExpiresAt { get; init; }
    public DateTimeOffset? RevokedAt { get; init; }
}
