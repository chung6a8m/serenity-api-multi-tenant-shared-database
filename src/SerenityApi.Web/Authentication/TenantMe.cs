using System.Security.Claims;
using SerenityApi.Warehouse;

namespace SerenityApi.Authentication;

internal static class TenantMe
{
    internal const string Path = "/api/v2/me";

    internal static async Task<IResult> GetAsync(ClaimsPrincipal user, ITenantContext tenant, TenantAuthority authority, IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var subject = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (tenant is not TenantContext validated || !AccountRevision.TryRead(user, out var revision))
            return Results.Challenge(authenticationSchemes: [ApiBearerAuthenticationHandler.SchemeName]);

        var (memberships, permissions) = await SecurityAuthorityUnavailableException.ReadAsync(
            () => authority.ReadProfileAsync(tenant.TenantId, tenant.UserId, revision, cancellationToken));
        var active = memberships.SingleOrDefault(membership => membership.TenantId == tenant.TenantId);
        if (active is null || active.Version != validated.AuthorityVersion)
            return Results.Challenge(authenticationSchemes: [ApiBearerAuthenticationHandler.SchemeName]);

        var operations = OperationsFor(permissions, configuration.GetValue<bool>(TenantWarehouseCutover.Setting));

        return Results.Json(new Profile(subject!, active.DisplayName, active.TenantId, active.TenantRevision,
            active.MembershipRevision, active.PermissionRevision, memberships.Select(membership => new TenantOption(membership.TenantId, membership.Name)).ToArray(),
            permissions, operations), JSON.Defaults.Strict);
    }

    private static string[] OperationsFor(string[] permissions, bool warehouseCutoverEnabled)
    {
        var operations = new List<string> { "Me.Get", "TenantContext.Get" };
        if (permissions.Contains(WarehousePermissionKeys.Read, StringComparer.Ordinal))
        {
            operations.AddRange(["Warehouse.List", "Warehouse.Lookup", "Warehouse.Retrieve"]);
            if (warehouseCutoverEnabled)
            {
                if (permissions.Contains(WarehousePermissionKeys.Create, StringComparer.Ordinal))
                    operations.Add("Warehouse.Create");
                if (permissions.Contains(WarehousePermissionKeys.Update, StringComparer.Ordinal))
                    operations.Add("Warehouse.Update");
                if (permissions.Contains(WarehousePermissionKeys.Delete, StringComparer.Ordinal))
                    operations.Add("Warehouse.Delete");
            }
        }
        if (permissions.Contains(TenantPermissions.Admin, StringComparer.Ordinal))
            operations.AddRange(["Administration.Role.List", "Administration.Role.Lookup", "Administration.Role.Reference",
                "Administration.Role.Create", "Administration.Role.SetPermissions",
                "Administration.Membership.List", "Administration.Membership.SetRoles", "Administration.Membership.SetPermissions",
                "Administration.Membership.SetActive"]);
        return [.. operations];
    }

    private sealed record Profile(string Subject, string DisplayName, Guid ActiveTenantId, long TenantRevision,
        long MembershipRevision, long PermissionRevision, TenantOption[] Tenants, string[] Permissions, string[] Operations);

    private sealed record TenantOption(Guid TenantId, string Name);
}
