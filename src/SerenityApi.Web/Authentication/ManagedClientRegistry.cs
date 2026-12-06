using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

namespace SerenityApi.Authentication;

internal sealed class ManagedClientState
{
    public string ClientId { get; init; } = null!;
    public string? ApplicationId { get; set; }
    public string Fingerprint { get; set; } = null!;
    public long Generation { get; set; }
    public bool Enabled { get; set; }
}

internal sealed record ManagedClientSnapshot(string ApplicationId, long Generation, ManagedClientRegistration Policy)
{
    internal string ClientId => Policy.ClientId;
    internal bool Enabled => Policy.Enabled;
}

internal interface IManagedClientRegistry
{
    Task<ManagedClientSnapshot?> GetCurrentAsync(string? clientId, CancellationToken cancellationToken);
}

internal sealed class ManagedClientRegistry(AuthDbContext database, IOpenIddictApplicationManager applications,
    IReadOnlyDictionary<string, ManagedClientRegistration> manifest) : IManagedClientRegistry
{
    public Task<ManagedClientSnapshot?> GetCurrentAsync(string? clientId, CancellationToken cancellationToken) =>
        ReadAsync(clientId, lockForCommit: false, cancellationToken);

    internal Task<ManagedClientSnapshot?> LockCurrentAsync(string? clientId, CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is null)
            throw new InvalidOperationException("A managed client commit check requires a SQL transaction.");
        return ReadAsync(clientId, lockForCommit: true, cancellationToken);
    }

    private async Task<ManagedClientSnapshot?> ReadAsync(string? clientId, bool lockForCommit, CancellationToken cancellationToken)
    {
        if (clientId is null || !manifest.TryGetValue(clientId, out var policy) || !policy.Enabled)
            return null;

        var source = lockForCommit ? database.ManagedClients.FromSqlInterpolated($"""
            SELECT ClientId, ApplicationId, Fingerprint, Generation, Enabled
            FROM auth.ManagedClients WITH (HOLDLOCK) WHERE ClientId = {clientId}
            """) : database.ManagedClients;
        var state = await source.AsNoTracking().SingleOrDefaultAsync(row => row.ClientId == clientId, cancellationToken);
        if (state is not { Enabled: true, ApplicationId: { } id } || state.ClientId != clientId ||
            state.Fingerprint != policy.Fingerprint)
            return null;

        var application = await applications.FindByIdAsync(id, cancellationToken);
        return application is not null && await MatchesApplicationAsync(applications, application, policy.ToApplication(), cancellationToken)
            ? new(id, state.Generation, policy) : null;
    }

    internal async Task<string[]> GetBrowserOriginsAsync(CancellationToken cancellationToken)
    {
        var origins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var policy in manifest.Values.Where(policy => policy.Enabled && policy.BrowserOrigins.Length != 0))
            if (await GetCurrentAsync(policy.ClientId, cancellationToken) is { } current)
                origins.UnionWith(current.Policy.BrowserOrigins);
        return origins.ToArray();
    }

    internal async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        var rows = await database.ManagedClients.AsNoTracking().ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            if (!manifest.TryGetValue(row.ClientId, out var policy))
            {
                if (row.Enabled || row.ApplicationId is not null)
                    return false;
                continue;
            }

            if (row.Enabled != policy.Enabled || row.Fingerprint != policy.Fingerprint ||
                row.ApplicationId is not { } id ||
                await applications.FindByIdAsync(id, cancellationToken) is not { } application ||
                !await MatchesApplicationAsync(applications, application, policy.ToApplication(), cancellationToken) ||
                await applications.GetDisplayNameAsync(application, cancellationToken) != policy.DisplayName)
                return false;
        }
        return manifest.Keys.All(key => rows.Any(row => row.ClientId == key));
    }

    internal static async Task<bool> MatchesApplicationAsync(IOpenIddictApplicationManager applications,
        object application, OpenIddictApplicationDescriptor desired, CancellationToken cancellationToken)
    {
        var actual = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(actual, application, cancellationToken);
        return actual.ClientId == desired.ClientId && actual.ApplicationType == desired.ApplicationType &&
            actual.ClientType == desired.ClientType && string.IsNullOrEmpty(actual.ClientSecret) &&
            actual.RedirectUris.Select(uri => uri.OriginalString)
                .ToHashSet(StringComparer.Ordinal).SetEquals(desired.RedirectUris.Select(uri => uri.OriginalString)) &&
            actual.PostLogoutRedirectUris.Count == 0 && actual.Permissions.SetEquals(desired.Permissions) &&
            actual.Requirements.SetEquals(desired.Requirements) && actual.Settings.Count == 0;
    }
}
