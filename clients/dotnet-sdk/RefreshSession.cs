namespace SerenityApi.Sdk;

public sealed class TokenSet(string accessToken, string refreshToken, TimeSpan lifetime)
{
    public string AccessToken { get; } = accessToken;
    public string RefreshToken { get; } = refreshToken;
    public TimeSpan Lifetime { get; } = lifetime;
}

public sealed class OAuthAuthorityUnavailableException() : Exception("The OAuth authority is temporarily unavailable");

public sealed class ReauthenticationRequiredException() : Exception("Authorization is required");

/// <summary>
/// One in-memory coordinator per token family. The OAuth delegate owns its request timeout.
/// </summary>
public sealed class RefreshSession
{
    private readonly Lock gate = new();
    private readonly Func<string, Task<TokenSet>> refresh;
    private readonly TimeProvider clock;
    private ReceivedTokens? tokens;
    private TaskCompletionSource<string>? pending;

    public RefreshSession(TokenSet initial, Func<string, Task<TokenSet>> refresh, TimeProvider? clock = null)
    {
        this.refresh = refresh;
        this.clock = clock ?? TimeProvider.System;
        tokens = Receive(initial);
    }

    public ValueTask<string> GetAccessTokenAsync(CancellationToken cancellationToken = default) =>
        AccessAsync(forceRefresh: false, cancellationToken);

    public ValueTask<string> RefreshAccessTokenAsync(CancellationToken cancellationToken = default) =>
        AccessAsync(forceRefresh: true, cancellationToken);

    public void Clear()
    {
        lock (gate)
        {
            tokens = null;
            pending?.TrySetException(new ReauthenticationRequiredException());
        }
    }

    private async ValueTask<string> AccessAsync(bool forceRefresh, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TaskCompletionSource<string> rotation;
        string? previousRefreshToken = null;
        lock (gate)
        {
            if (tokens is not { } current)
                throw new ReauthenticationRequiredException();
            if (pending is null)
            {
                if (!forceRefresh && current.Value.Lifetime - clock.GetElapsedTime(current.ReceivedAt) > TimeSpan.FromSeconds(30))
                    return current.Value.AccessToken;
                pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
                previousRefreshToken = current.Value.RefreshToken;
            }
            rotation = pending;
        }

        if (previousRefreshToken is not null)
            _ = RotateAsync(rotation, previousRefreshToken);
        return await rotation.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RotateAsync(TaskCompletionSource<string> rotation, string previousRefreshToken)
    {
        try
        {
            if (rotation.Task.IsCompleted)
                return;
            var replacement = Receive(await refresh(previousRefreshToken).ConfigureAwait(false));
            lock (gate)
            {
                if (tokens is null || string.Equals(replacement.Value.RefreshToken, previousRefreshToken, StringComparison.Ordinal))
                    throw new ReauthenticationRequiredException();
                tokens = replacement;
                pending = null;
                rotation.TrySetResult(replacement.Value.AccessToken);
            }
        }
        catch (Exception exception)
        {
            // The authority may have committed rotation even when the caller gets an error.
            lock (gate)
            {
                tokens = null;
                pending = null;
                rotation.TrySetException(exception is OAuthAuthorityUnavailableException
                    ? exception : new ReauthenticationRequiredException());
            }
        }
    }

    private ReceivedTokens Receive(TokenSet value)
    {
        if (string.IsNullOrWhiteSpace(value.AccessToken) || string.IsNullOrWhiteSpace(value.RefreshToken) ||
            value.Lifetime <= TimeSpan.Zero)
            throw new ReauthenticationRequiredException();
        return new(value, clock.GetTimestamp());
    }

    private sealed record ReceivedTokens(TokenSet Value, long ReceivedAt);
}
