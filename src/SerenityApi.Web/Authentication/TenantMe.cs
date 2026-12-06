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

        var memberships = await SecurityAuthorityUnavailableException.ReadAsync(
            () => authority.ReadProfileAsync(tenant.UserId, revision, cancellationToken));
        var active = memberships.SingleOrDefault(membership => membership.TenantId == tenant.TenantId);
        if (active is null || active.Version != validated.AuthorityVersion)
            return Results.Challenge(authenticationSchemes: [ApiBearerAuthenticationHandler.SchemeName]);

        string[] operations = ["Me.Get", "TenantContext.Get", "Warehouse.List", "Warehouse.Lookup", "Warehouse.Retrieve"];
        if (configuration.GetValue<bool>(TenantWarehouseCutover.Setting))
            operations = [.. operations, "Warehouse.Create", "Warehouse.Update", "Warehouse.Delete"];

        return Results.Json(new Profile(subject!, active.DisplayName, active.TenantId, active.TenantRevision,
            active.MembershipRevision, memberships.Select(membership => new TenantOption(membership.TenantId, membership.Name)).ToArray(),
            [], operations), JSON.Defaults.Strict);
    }

    private sealed record Profile(string Subject, string DisplayName, Guid ActiveTenantId, long TenantRevision,
        long MembershipRevision, TenantOption[] Tenants, string[] Permissions, string[] Operations);

    private sealed record TenantOption(Guid TenantId, string Name);
}
