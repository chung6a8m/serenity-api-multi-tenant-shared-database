using SerenityApi.Lookups;
using System.Data;
using System.Security.Cryptography;
using System.Text.Json;

namespace SerenityApi.Administration;

internal sealed class TenantRoleCatalog(Guid tenantId) : ILookupSource<TenantRoleItem>
{
    internal async Task<TenantRoleItem[]> ReadAsync(IDbConnection connection, string? search, int skip, int take,
        CancellationToken cancellationToken)
    {
        var pattern = search is null ? null : "%" + search.Replace("~", "~~", StringComparison.Ordinal)
            .Replace("%", "~%", StringComparison.Ordinal).Replace("_", "~_", StringComparison.Ordinal)
            .Replace("[", "~[", StringComparison.Ordinal) + "%";
        return (await SqlMapper.QueryAsync<TenantRoleItem>(connection, """
            SELECT RoleId, RoleName FROM dbo.TenantRoles WITH (HOLDLOCK)
            WHERE TenantId = @tenantId AND (@pattern IS NULL OR RoleName LIKE @pattern ESCAPE N'~')
            ORDER BY NormalizedRoleName, RoleId OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;
            """, new { tenantId, pattern, skip, take }, cancellationToken: cancellationToken)).ToArray();
    }

    async Task<LookupPage<TenantRoleItem>> ILookupSource<TenantRoleItem>.ReadAsync(IDbConnection connection, LookupQuery query,
        CancellationToken cancellationToken)
    {
        var roles = await ReadAsync(connection, query.Search, query.Skip, query.Take + 1, cancellationToken);
        return new(roles.Take(query.Take).ToArray(), query.Skip, query.Take, roles.Length > query.Take);
    }

    internal async Task<TenantRoleReferenceResponse> ReadReferenceAsync(IDbConnection connection, string? knownRevision,
        CancellationToken cancellationToken)
    {
        var roles = await ReadAsync(connection, null, 0, AdminRoleReference.MaximumRows + 1, cancellationToken);
        if (roles.Length > AdminRoleReference.MaximumRows)
            throw new ValidationError("ReferenceCatalogTooLarge", null, "Use role lookup for a larger catalog.");

        var versioned = JsonSerializer.SerializeToUtf8Bytes(new { Schema = 1, TenantId = tenantId, Roles = roles });
        var revision = Convert.ToHexStringLower(SHA256.HashData(versioned));
        var unchanged = string.Equals(knownRevision, revision, StringComparison.OrdinalIgnoreCase);
        return new(revision, unchanged, unchanged ? [] : roles);
    }
}

public sealed record TenantRoleLookupResponse(TenantRoleItem[] Entities, int Skip, int Take, bool More);
public sealed record TenantRoleReferenceResponse(string Revision, bool Unchanged, TenantRoleItem[] Entities);
