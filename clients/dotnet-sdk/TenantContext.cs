using System.Text.Json;

namespace SerenityApi.Sdk.Tenant;

public static class TenantContext
{
    public static async Task<TenantMeResponse> ReadProfileAsync(ApiClient api, Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("A valid tenant ID is required.", nameof(tenantId));

        var profile = await api.GetMeAsync(cancellationToken);
        if (profile.ActiveTenantId != tenantId || profile.Tenants?.Any(tenant => tenant.TenantId == tenantId) != true)
            throw new ReauthenticationRequiredException();

        return profile;
    }

    public static string SessionPartition(ClientProfile profile, string subject, Guid tenantId)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("A valid tenant ID is required.", nameof(tenantId));

        return JsonSerializer.Serialize(new[] { profile.SessionPartition(subject), tenantId.ToString("D") });
    }
}
