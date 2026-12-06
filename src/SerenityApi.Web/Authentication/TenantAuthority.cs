using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace SerenityApi.Authentication;

public sealed class TenantAuthority(ISqlConnections connections, AuthDbContext database)
{
    internal async Task<Membership?> ReadAsync(Guid tenantId, int userId, CancellationToken cancellationToken)
    {
        // Code exchange and rotation share the existing issuance transaction. Hold
        // the authority rows through its commit. Standalone reads hold them for one statement.
        if (database.Database.CurrentTransaction is { } transaction)
            return await QueryAsync(database.Database.GetDbConnection(), transaction.GetDbTransaction(),
                tenantId, userId, cancellationToken);

        using var connection = connections.NewByKey("Default");
        return await QueryAsync(connection, null, tenantId, userId, cancellationToken);
    }

    private static async Task<Membership?> QueryAsync(IDbConnection connection, IDbTransaction? transaction, Guid tenantId,
        int userId, CancellationToken cancellationToken) =>
        (await SqlMapper.QueryAsync<Membership>(connection, """
            SELECT t.Name, t.SecurityRevision AS TenantRevision, m.SecurityRevision AS MembershipRevision, m.MembershipStamp
            FROM dbo.TenantMemberships AS m WITH (HOLDLOCK)
            INNER JOIN dbo.Tenants AS t WITH (HOLDLOCK) ON t.TenantId = m.TenantId
            WHERE m.TenantId = @tenantId AND m.UserId = @userId
                AND m.IsActive = 1 AND t.IsActive = 1;
            """, new { tenantId, userId }, transaction, cancellationToken: cancellationToken)).SingleOrDefault();

    internal sealed record Membership(string Name, long TenantRevision, long MembershipRevision, Guid MembershipStamp)
    {
        internal string Version => FormattableString.Invariant($"{TenantRevision}:{MembershipRevision}:{MembershipStamp:D}");
    }
}
