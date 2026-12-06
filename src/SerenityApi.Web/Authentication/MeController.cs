using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;
using OpenIddict.Validation.AspNetCore;
using SerenityApi.Administration;
using System.Security.Claims;

namespace SerenityApi.Authentication;

[Authorize(AuthenticationSchemes = BearerScheme)]
[EnableCors(ProofAuthentication.SessionCorsPolicy)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class MeController(ISqlConnections connections, IPermissionService permissions) : Controller
{
    private const string BearerScheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;

    [HttpGet("/api/v1/me")]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var subject = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!AccountRevision.TryReadSubject(subject, out var userId) ||
            !AccountRevision.TryRead(User, out var revision))
            return ApiBearer.InvalidTokenChallenge();

        if (HttpContext.RequestServices.GetService<IManagedClientRegistry>() is { } registry)
        {
            var current = await SecurityAuthorityUnavailableException.ReadAsync(
                () => registry.GetCurrentAsync(User.GetClaim(Claims.ClientId), cancellationToken));
            if (current is null || !ManagedClientGuard.TryReadGeneration(User, out var generation) ||
                current.Generation != generation || !ManagedClientGuard.ScopesAllowed(current, User.GetScopes()))
                return ApiBearer.InvalidTokenChallenge();
        }

        using var connection = connections.NewFor<UserRow>();
        var fields = UserRow.Fields;
        var user = await SecurityAuthorityUnavailableException.ReadAsync(() =>
            connection.TryByIdAsync<UserRow>(userId, query =>
                query.Select(fields.DisplayName, fields.IsActive, fields.SecurityRevision), cancellationToken));
        if (user is not { IsActive: 1, DisplayName: not null } || user.SecurityRevision != revision)
            return ApiBearer.InvalidTokenChallenge();

        var (visiblePermissions, operations) = ApiOperationCapabilities.ForCaller(User, permissions);
        var profile = new MeResponse(subject!, user.DisplayName, visiblePermissions, operations);
        return new JsonResult(profile, JSON.Defaults.Strict);
    }

    private sealed record MeResponse(string Subject, string DisplayName, string[] Permissions, string[] Operations);
}
