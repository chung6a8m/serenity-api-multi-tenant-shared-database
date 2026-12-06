using Microsoft.AspNetCore.DataProtection;
using OpenIddict.Abstractions;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace SerenityApi.Authentication;

public sealed class TenantProof(IDataProtectionProvider protection, bool enabled, bool warehouseCutoverEnabled = false)
{
    internal const string EnabledSetting = "Authentication:EnableTenantProof";
    internal const string ClientId = "mtsd-tenant-proof";
    internal const string WebClientId = "mtsd-tenant-web";
    internal const string NativeClientId = "mtsd-tenant-native";

    internal static bool IsClient(string? clientId) => clientId is ClientId or WebClientId or NativeClientId;
    internal const string Scope = "tenant.context";
    internal const string Audience = "tenant-context-proof";
    internal const string TenantIdClaim = "tenant_id";
    internal const string VersionClaim = "mt_authority_version";
    internal const string ConsentField = "tenant_consent";
    internal const string TenantHeader = "X-Tenant-Id";
    internal const string Endpoint = "/api/v2/tenant-context";
    internal const string Policy = "TenantContextProof";

    internal bool Enabled { get; } = enabled;
    internal bool WarehouseCutoverEnabled { get; } = warehouseCutoverEnabled;

    internal static bool IsEndpoint(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<TenantProofEndpoint>() is not null;

    internal static bool IsTenantScope(IEnumerable<string> scopes) =>
        scopes.All(scope => scope is Scope or Scopes.OfflineAccess) && scopes.Contains(Scope);

    internal static bool TryReadTenant(ClaimsPrincipal principal, out Guid? tenantId)
    {
        tenantId = null;
        var claims = principal.FindAll(TenantIdClaim).ToArray();
        if (!principal.HasScope(Scope))
            return claims.Length == 0 && !principal.HasClaim(claim => claim.Type == VersionClaim);
        if (claims is not [var claim] || !TryParseId(claim.Value, out var id) || !IsTenantScope(principal.GetScopes()))
            return false;

        tenantId = id;
        return true;
    }

    internal static bool TryParseId(string? raw, out Guid value) =>
        Guid.TryParseExact(raw, "D", out value) && raw!.Length == 36 && value != Guid.Empty;

    internal string ProtectConsent(OpenIddictRequest request, string subject, Guid browserLoginId,
        Guid tenantId, string authorityVersion) => ConsentProtector().Protect(
            ConsentPayload(request, subject, browserLoginId, tenantId, authorityVersion), TimeSpan.FromMinutes(10));

    internal bool VerifyConsent(string? proof, OpenIddictRequest request, string subject, Guid browserLoginId,
        Guid tenantId, string authorityVersion)
    {
        if (string.IsNullOrEmpty(proof))
            return false;
        try
        {
            return string.Equals(ConsentProtector().Unprotect(proof),
                ConsentPayload(request, subject, browserLoginId, tenantId, authorityVersion), StringComparison.Ordinal);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private ITimeLimitedDataProtector ConsentProtector() =>
        protection.CreateProtector("SerenityApi.TenantProof.Consent.v1").ToTimeLimitedDataProtector();

    private static string ConsentPayload(OpenIddictRequest request, string subject, Guid browserLoginId,
        Guid tenantId, string authorityVersion) => JsonSerializer.Serialize(new
        {
            subject, browserLoginId, tenantId, authorityVersion,
            request.ClientId, request.RedirectUri, request.State, request.CodeChallenge,
            request.CodeChallengeMethod, request.ResponseType, request.ResponseMode, request.Scope
        });

    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class TenantProofEndpoint : Attribute { }
}
