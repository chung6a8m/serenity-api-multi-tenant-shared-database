using System.Buffers.Binary;
using System.Data;
using System.Security.Cryptography;
using System.Text;

namespace SerenityApi.Administration;

public sealed class AdminRoleReferenceRequest
{
    public string? KnownRevision { get; init; }
}

public sealed record AdminRoleReferenceResponse(string Revision, bool Unchanged, IReadOnlyList<AdminRoleLookupItem> Entities);

public sealed class AdminRoleReference(TimeProvider clock, ILogger<AdminRoleReference> logger) : IDisposable
{
    internal const int MaximumRows = 500;
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);
    private readonly object stateLock = new();
    private readonly SemaphoreSlim refill = new(1);
    private Snapshot? current;
    private long generation;
    private bool bypass;

    internal Task<AdminRoleReferenceResponse> ReadAsync(IDbConnection connection, string? knownRevision,
        CancellationToken cancellationToken) =>
        ReadAsync(token => AdministrationReader.ReadRoleReferenceAsync(connection, token), knownRevision, cancellationToken);

    internal async Task<AdminRoleReferenceResponse> ReadAsync(Func<CancellationToken, Task<AdminRoleLookupItem[]>> load,
        string? knownRevision, CancellationToken cancellationToken)
    {
        if (knownRevision is { Length: > 128 } || knownRevision?.Any(c => c is < '!' or > '~') == true)
            throw AdminRequestLimits.InvalidRequest();

        lock (stateLock)
        {
            if (WarmSnapshot() is { } warm)
                return Respond(warm, knownRevision);
        }

        await refill.WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long observedGeneration;
                lock (stateLock)
                {
                    if (WarmSnapshot() is { } warm)
                        return Respond(warm, knownRevision);
                    observedGeneration = generation;
                }

                var started = clock.GetTimestamp();
                var rows = await load(cancellationToken);
                lock (stateLock)
                {
                    if (observedGeneration != generation)
                        continue;
                    if (rows.Length > MaximumRows)
                        throw new ValidationError("ReferenceCatalogTooLarge", null, "Use the paged role lookup for this catalog.");
                    var snapshot = new Snapshot(RevisionFor(rows), Array.AsReadOnly(rows), started);
                    if (!bypass)
                        current = snapshot;
                    return Respond(snapshot, knownRevision);
                }
            }
        }
        finally
        {
            refill.Release();
        }
    }

    // OnCommit calls this after SQL has committed. Fence the refill and remove warm data
    // before invoking diagnostics. A failing log provider must not change the mutation outcome.
    internal void Invalidate()
    {
        lock (stateLock)
        {
            generation++;
            current = null;
        }

        try
        {
            logger.LogDebug("Invalidated the committed role reference snapshot.");
        }
        catch (Exception)
        {
            lock (stateLock)
            {
                bypass = true;
                generation++;
                current = null;
            }

            try
            {
                logger.LogError("Role reference caching was disabled after a committed role change because invalidation diagnostics failed.");
            }
            catch (Exception)
            {
                // A failed log provider must not turn a committed write into an error response.
            }
        }
    }

    internal static string RevisionFor(IReadOnlyList<AdminRoleLookupItem> rows)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("SAPI-10/RoleReference/v1\0"u8);
        Span<byte> integer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(integer, (uint)rows.Count);
        hash.AppendData(integer);
        foreach (var row in rows)
        {
            BinaryPrimitives.WriteInt32BigEndian(integer, row.RoleId);
            hash.AppendData(integer);
            var name = Encoding.UTF8.GetBytes(row.RoleName);
            BinaryPrimitives.WriteUInt32BigEndian(integer, (uint)name.Length);
            hash.AppendData(integer);
            hash.AppendData(name);
        }
        return "v1." + Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private Snapshot? WarmSnapshot() =>
        current is { } snapshot && clock.GetElapsedTime(snapshot.Started) < Lifetime ? snapshot : null;

    private static AdminRoleReferenceResponse Respond(Snapshot snapshot, string? knownRevision) =>
        string.Equals(snapshot.Revision, knownRevision, StringComparison.Ordinal)
            ? new(snapshot.Revision, true, [])
            : new(snapshot.Revision, false, snapshot.Rows);

    public void Dispose() => refill.Dispose();

    private sealed record Snapshot(string Revision, IReadOnlyList<AdminRoleLookupItem> Rows, long Started);
}
