using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;

namespace SerenityApi.Authentication;

public sealed class TenantAuthority(AuthDbContext database)
{
    // Issuance reads hold authority locks through the existing auth transaction.
    // Standalone reads use the same SQL and hold locks for one statement.
    internal Task<Membership?> ReadAsync(Guid tenantId, int userId, CancellationToken cancellationToken) =>
        ReadAsync(database.Database.GetDbConnection(), tenantId, userId, cancellationToken,
            database.Database.CurrentTransaction?.GetDbTransaction());

    internal static async Task<Membership?> ReadAsync(IDbConnection connection, Guid tenantId, int userId,
        CancellationToken cancellationToken, IDbTransaction? transaction = null) =>
        (await SqlMapper.QueryAsync<Membership>(connection, """
            SELECT t.Name, t.SecurityRevision AS TenantRevision, m.SecurityRevision AS MembershipRevision, m.MembershipStamp
            FROM dbo.TenantMemberships AS m WITH (HOLDLOCK)
            INNER JOIN dbo.Tenants AS t WITH (HOLDLOCK) ON t.TenantId = m.TenantId
            WHERE m.TenantId = @tenantId AND m.UserId = @userId
                AND m.IsActive = 1 AND t.IsActive = 1;
            """, new { tenantId, userId }, transaction,
            cancellationToken: cancellationToken)).SingleOrDefault();

    internal async Task<(ProfileMembership[] Memberships, string[] Permissions)> ReadProfileAsync(Guid tenantId,
        int userId, long accountRevision, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var memberships = await ReadProfileMembershipsAsync(userId, accountRevision, cancellationToken);
        var permissions = await TenantPermissions.ReadAsync(database.Database.GetDbConnection(),
            tenantId, userId, cancellationToken, transaction.GetDbTransaction());
        await transaction.CommitAsync(cancellationToken);
        return (memberships, permissions);
    }

    private async Task<ProfileMembership[]> ReadProfileMembershipsAsync(int userId, long accountRevision, CancellationToken cancellationToken) =>
        (await SqlMapper.QueryAsync<ProfileMembership>(database.Database.GetDbConnection(), """
            SELECT t.TenantId, t.Name, u.DisplayName, t.SecurityRevision AS TenantRevision,
                m.SecurityRevision AS MembershipRevision, m.MembershipStamp, t.PermissionRevision
            FROM dbo.TenantMemberships AS m WITH (HOLDLOCK)
            INNER JOIN dbo.Tenants AS t WITH (HOLDLOCK) ON t.TenantId = m.TenantId
            INNER JOIN dbo.Users AS u WITH (HOLDLOCK) ON u.UserId = m.UserId
            WHERE m.UserId = @userId AND m.IsActive = 1 AND t.IsActive = 1
                AND u.IsActive = 1 AND u.SecurityRevision = @accountRevision
            ORDER BY t.Name, t.TenantId;
            """, new { userId, accountRevision }, database.Database.CurrentTransaction?.GetDbTransaction(), cancellationToken: cancellationToken)).ToArray();

    internal sealed record ProfileMembership(Guid TenantId, string Name, string DisplayName,
        long TenantRevision, long MembershipRevision, Guid MembershipStamp, long PermissionRevision)
    {
        internal string Version => FormatVersion(TenantRevision, MembershipRevision, MembershipStamp);
    }

    internal sealed record Membership(string Name, long TenantRevision, long MembershipRevision, Guid MembershipStamp)
    {
        internal string Version => FormatVersion(TenantRevision, MembershipRevision, MembershipStamp);
    }

    private static string FormatVersion(long tenantRevision, long membershipRevision, Guid membershipStamp) =>
        FormattableString.Invariant($"{tenantRevision}:{membershipRevision}:{membershipStamp:D}");
}
