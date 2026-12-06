using System.Net;

namespace SerenityApi.Sdk;

/// <summary>
/// Opt-in memory cache for one authenticated context. Call SetClient on identity or client changes
/// and pass null on logout. Token rotation within the same context can retain the current client.
/// </summary>
public sealed class RoleReferenceCache(ApiClient client, TimeProvider? clock = null)
{
    private readonly TimeProvider clock = clock ?? TimeProvider.System;
    private readonly object stateLock = new();
    private ApiClient? client = client;
    private long epoch;
    private Snapshot? snapshot;
    private Flight? pending;

    public void SetClient(ApiClient? client)
    {
        lock (stateLock)
        {
            this.client = client;
            Clear();
        }
    }

    public void Invalidate()
    {
        lock (stateLock)
            Clear();
    }

    public Task<IReadOnlyList<AdminRoleLookupItem>> GetAsync()
    {
        lock (stateLock)
        {
            if (client is null)
                return Task.FromException<IReadOnlyList<AdminRoleLookupItem>>(
                    new ApiProtocolError("No authenticated role reference client"));
            if (snapshot is { } saved && clock.GetElapsedTime(saved.LoadedAt) < TimeSpan.FromSeconds(30))
                return Task.FromResult(saved.Rows);
            if (pending is not null)
                return pending.Completion.Task;

            var flight = new Flight(epoch);
            pending = flight;
            _ = LoadAsync(client, snapshot, flight);
            return flight.Completion.Task;
        }
    }

    private async Task LoadAsync(ApiClient client, Snapshot? saved, Flight flight)
    {
        var token = flight.Source.Token;
        try
        {
            var request = saved is null ? new AdminRoleReferenceRequest() : new() { KnownRevision = saved.Revision };
            var response = await client.AdminRoleReferenceAsync(request, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            Validate(response);
            if (response.Unchanged && saved is null)
            {
                response = await client.AdminRoleReferenceAsync(new() { KnownRevision = (string?)null }, token).ConfigureAwait(false);
                Validate(response);
                if (response.Unchanged)
                    throw new ApiProtocolError("Role reference did not return a full catalog");
            }

            lock (stateLock)
            {
                if (flight.Epoch != epoch)
                    return;
                if (response.Unchanged && response.Revision != saved?.Revision)
                    throw new ApiProtocolError("Role reference returned a mismatched revision");
                var rows = response.Unchanged && saved is not null ? saved.Rows : Array.AsReadOnly(response.Entities);
                snapshot = new(response.Revision, rows, clock.GetTimestamp());
                pending = null;
                flight.Completion.SetResult(rows);
            }
        }
        catch (Exception error)
        {
            lock (stateLock)
            {
                if (flight.Epoch != epoch)
                    return;
                pending = null;
                if (error is ApiError { Status: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
                    Clear();
                flight.Completion.SetException(error);
            }
        }
        finally
        {
            if (flight.Aborting is { } aborting)
            {
                try
                {
                    await aborting.ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // The old epoch is already detached even if a cancellation callback failed.
                }
            }
            flight.Source.Dispose();
        }
    }

    private static void Validate(AdminRoleReferenceResponse response)
    {
        if (response.Revision is not { Length: > 0 and <= 128 } || response.Revision.Any(c => c is < '!' or > '~') ||
            response.Entities is null || response.Entities.Length > 500 ||
            (response.Unchanged && response.Entities.Length != 0) ||
            response.Entities.Any(row => row is null || row.RoleId <= 0 || row.RoleName is null or { Length: > 100 }))
            throw new ApiProtocolError("Invalid role reference response");
    }

    private void Clear()
    {
        epoch++;
        snapshot = null;
        if (pending is not { } flight)
            return;
        pending = null;
        flight.Aborting = flight.Source.CancelAsync();
        flight.Completion.TrySetCanceled(flight.Source.Token);
    }

    private sealed record Snapshot(string Revision, IReadOnlyList<AdminRoleLookupItem> Rows, long LoadedAt);

    private sealed class Flight(long epoch)
    {
        internal long Epoch { get; } = epoch;
        internal CancellationTokenSource Source { get; } = new();
        internal TaskCompletionSource<IReadOnlyList<AdminRoleLookupItem>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task? Aborting { get; set; }
    }
}
