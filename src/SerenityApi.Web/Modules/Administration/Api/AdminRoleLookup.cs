using SerenityApi.Lookups;
using System.Data;

namespace SerenityApi.Administration;

public sealed class AdminRoleLookupRequest
{
    public string? Search { get; init; }
    public int? Skip { get; init; }
    public int? Take { get; init; }
}

public sealed record AdminRoleLookupItem(int RoleId, string RoleName);

public sealed record AdminRoleLookupResponse(AdminRoleLookupItem[] Entities, int Skip, int Take, bool More);

public sealed class AdminRoleLookupSource(AdministrationReader reader) : ILookupSource<AdminRoleLookupItem>
{
    Task<LookupPage<AdminRoleLookupItem>> ILookupSource<AdminRoleLookupItem>.ReadAsync(
        IDbConnection connection, LookupQuery query, CancellationToken cancellationToken)
    {
        connection.SetCommandTimeout(5);
        return reader.LookupRolesAsync(connection, query, cancellationToken);
    }
}
