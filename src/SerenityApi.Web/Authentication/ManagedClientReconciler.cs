using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using System.Data;

namespace SerenityApi.Authentication;

internal sealed record ManagedClientChange(string ClientId, string Action, long Generation);

internal sealed class ManagedClientReconciler(AuthDbContext database, IOpenIddictApplicationManager applications, TimeProvider clock)
{
    internal async Task<IReadOnlyList<ManagedClientChange>> RunAsync(
        IReadOnlyDictionary<string, ManagedClientRegistration> manifest, bool apply, string? adopt,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        // Serialize operator commands. Apply takes exclusive registry locks before touching any
        // official application or family. Commit-time readers take shared locks in the same order.
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = N'SerenityApi.ManagedClients',
                @LockMode = {(apply ? "Exclusive" : "Shared")}, @LockOwner = N'Transaction';
            IF @result < 0 THROW 51000, 'Could not lock managed client inventory', 1;
            """, cancellationToken);
        var rows = apply
            ? await database.ManagedClients.FromSqlRaw("""
                SELECT ClientId, ApplicationId, Fingerprint, Generation, Enabled
                FROM auth.ManagedClients WITH (XLOCK, HOLDLOCK)
                """).ToListAsync(cancellationToken)
            : await database.ManagedClients.ToListAsync(cancellationToken);
        var states = rows.ToDictionary(row => row.ClientId, StringComparer.OrdinalIgnoreCase);
        var changes = new List<ManagedClientChange>();
        foreach (var clientId in states.Keys.Union(manifest.Keys, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal))
        {
            states.TryGetValue(clientId, out var state);
            manifest.TryGetValue(clientId, out var policy);
            if (state is not null && policy is null &&
                manifest.Keys.Any(key => key.Equals(clientId, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Managed client ID casing cannot change.");

            if (policy is null && state!.ApplicationId is null)
                continue;

            var application = await applications.FindByClientIdAsync(clientId, cancellationToken);
            var applicationId = application is null ? null : await applications.GetIdAsync(application, cancellationToken);
            var descriptor = policy?.ToApplication();
            var matches = application is not null && descriptor is not null &&
                await ManagedClientRegistry.MatchesApplicationAsync(applications, application, descriptor, cancellationToken);
            var adoption = state is null && application is not null && adopt == clientId && matches;
            if (!adoption && applicationId != state?.ApplicationId)
                throw new InvalidOperationException("An official application conflicts with managed client ownership.");

            var securityChange = state is null || policy is null || state.Fingerprint != policy.Fingerprint ||
                state.Enabled != policy.Enabled || !matches;
            var displayChange = application is not null && policy is not null &&
                await applications.GetDisplayNameAsync(application, cancellationToken) != policy.DisplayName;
            var generation = securityChange ? checked((state?.Generation ?? 0) + 1) : state!.Generation;
            var action = adoption ? "Adopt" : state is null ? "Create" : policy is null ? "Remove" :
                state.ApplicationId is null ? "Recreate" : state.Enabled && !policy.Enabled ? "Disable" :
                !state.Enabled && policy.Enabled ? "Enable" : securityChange ? "SecurityUpdate" :
                displayChange ? "DisplayName" : "Unchanged";
            changes.Add(new(clientId, action, generation));

            if (!apply || action == "Unchanged")
                continue;

            var row = state ?? new ManagedClientState { ClientId = clientId };
            if (securityChange)
            {
                var now = clock.GetUtcNow();
                await database.TokenFamilies.Where(family => family.ClientId == clientId && family.RevokedAt == null)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(family => family.RevokedAt, now), cancellationToken);
            }

            if (descriptor is null)
            {
                await applications.DeleteAsync(application!, cancellationToken);
                row.ApplicationId = null;
            }
            else
            {
                if (application is null)
                    application = await applications.CreateAsync(descriptor, cancellationToken);
                else if (!matches || displayChange)
                    await applications.UpdateAsync(application, descriptor, cancellationToken);
                row.ApplicationId = await applications.GetIdAsync(application, cancellationToken)
                    ?? throw new InvalidOperationException("Missing official application binding.");
                row.Fingerprint = policy!.Fingerprint;
            }

            row.Enabled = policy?.Enabled ?? false;
            row.Generation = generation;
            if (state is null)
                database.ManagedClients.Add(row);
        }

        if (adopt is not null && !changes.Any(change => change.ClientId == adopt && change.Action == "Adopt"))
            throw new InvalidOperationException("The specified legacy client cannot be adopted.");

        if (apply)
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(CancellationToken.None);
        }
        return changes;
    }
}
