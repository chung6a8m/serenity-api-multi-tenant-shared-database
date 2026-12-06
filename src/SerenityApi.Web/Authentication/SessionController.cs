using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using OpenIddict.Validation.AspNetCore;
using System.Security.Claims;
using System.Text.Json;

namespace SerenityApi.Authentication;

[Route("api/v1/sessions")]
[Authorize(AuthenticationSchemes = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)]
[EnableCors(ProofAuthentication.SessionCorsPolicy)]
[ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
[IgnoreAntiforgeryToken]
public sealed class SessionController(SessionService sessions, AccountSecurityStore accountSecurity) : Controller
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        if (!TryReadCaller(out var subject, out var revision) ||
            !Guid.TryParseExact(User.FindFirstValue(TokenFamily.IdClaim), "D", out var current))
            return ApiBearer.InvalidTokenChallenge();

        return StrictJson(new { Entities = await sessions.ListAsync(subject, revision, current, cancellationToken) },
            StatusCodes.Status200OK);
    }

    [HttpPost("revoke")]
    public async Task<IActionResult> Revoke(CancellationToken cancellationToken)
    {
        if (!TryReadCaller(out var subject, out var revision))
            return ApiBearer.InvalidTokenChallenge();
        if (!Request.HasJsonContentType())
            return StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if (await ReadRequestAsync<RevokeSessionRequest>(cancellationToken) is not { } request ||
            request.SessionId == Guid.Empty)
            return InvalidRequest();
        if (!await sessions.RevokeAsync(subject, revision, request.SessionId, cancellationToken))
            return Error(StatusCodes.Status404NotFound, "EntityNotFound", "The session was not found.");

        return StrictJson(new ServiceResponse(), StatusCodes.Status200OK);
    }

    [HttpPost("revoke-all")]
    public async Task<IActionResult> RevokeAll(CancellationToken cancellationToken)
    {
        if (!TryReadCaller(out var subject, out var revision) || !AccountRevision.TryReadSubject(subject, out var userId))
            return ApiBearer.InvalidTokenChallenge();
        if (!Request.HasJsonContentType())
            return StatusCode(StatusCodes.Status415UnsupportedMediaType);
        if (await ReadRequestAsync<RevokeAllSessionsRequest>(cancellationToken) is null)
            return InvalidRequest();
        if (accountSecurity.RevokeAll(userId, revision) is null)
            return ApiBearer.InvalidTokenChallenge();

        return StrictJson(new ServiceResponse(), StatusCodes.Status200OK);
    }

    private bool TryReadCaller(out string subject, out long revision)
    {
        subject = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
        return AccountRevision.TryRead(User, out revision) && subject.Length != 0;
    }

    private async Task<T?> ReadRequestAsync<T>(CancellationToken cancellationToken) where T : class
    {
        try
        {
            return await Request.ReadFromJsonAsync<T>(JSON.Defaults.Strict, cancellationToken);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private JsonResult InvalidRequest() => Error(StatusCodes.Status400BadRequest, "InvalidRequest",
        "The request body is not valid for this operation.");

    private JsonResult Error(int statusCode, string code, string message) =>
        StrictJson(new ServiceResponse { Error = new ServiceError { Code = code, Message = message } }, statusCode);

    private static JsonResult StrictJson(object payload, int statusCode) =>
        new(payload, JSON.Defaults.Strict) { StatusCode = statusCode };

    private sealed record RevokeSessionRequest(Guid SessionId);
    private sealed record RevokeAllSessionsRequest;
}
