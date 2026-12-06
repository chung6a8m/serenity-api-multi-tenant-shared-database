using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace SerenityApi.Authentication;

public sealed class TenantAuthority(AuthDbContext database)
{
    // Issuance reads hold authority locks through the existing auth transaction.
    // Standalone reads use the same SQL and hold locks for one statement.
    internal async Task<Membership?> ReadAsync(Guid tenantId, int userId, CancellationToken cancellationToken) =>
        (await SqlMapper.QueryAsync<Membership>(database.Database.GetDbConnection(), """
            SELECT t.Name, t.SecurityRevision AS TenantRevision, m.SecurityRevision AS MembershipRevision, m.MembershipStamp
            FROM dbo.TenantMemberships AS m WITH (HOLDLOCK)
            INNER JOIN dbo.Tenants AS t WITH (HOLDLOCK) ON t.TenantId = m.TenantId
            WHERE m.TenantId = @tenantId AND m.UserId = @userId
                AND m.IsActive = 1 AND t.IsActive = 1;
            """, new { tenantId, userId }, database.Database.CurrentTransaction?.GetDbTransaction(),
            cancellationToken: cancellationToken)).SingleOrDefault();

    internal sealed record Membership(string Name, long TenantRevision, long MembershipRevision, Guid MembershipStamp)
    {
        internal string Version => FormattableString.Invariant($"{TenantRevision}:{MembershipRevision}:{MembershipStamp:D}");
    }
}
