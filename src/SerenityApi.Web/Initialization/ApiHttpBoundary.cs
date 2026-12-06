using SerenityApi.Authentication;

namespace SerenityApi.Initialization;

internal static class ApiHttpBoundary
{
    public static bool AppliesTo(HttpContext context) =>
        context.Request.Path.StartsWithSegments("/api/v1") || TenantProof.IsEndpoint(context);

    public static void UseApiHttpBoundary(this WebApplication app) => app.UseWhen(AppliesTo, api =>
    {
        api.UseStatusCodePages(async status =>
        {
            var context = status.HttpContext;
            await WriteAsync(context, ErrorForStatus(context, context.Response.StatusCode));
        });
        api.Use(async (context, next) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            try
            {
                await next(context);
            }
            catch (Exception exception) when (!context.Response.HasStarted &&
                !context.RequestAborted.IsCancellationRequested)
            {
                var (status, error) = ErrorForException(context, exception, app.Logger);
                context.Response.StatusCode = status;
                await WriteAsync(context, error);
            }
        });
    });

    internal static (int Status, ServiceResponse Response) ErrorForException(HttpContext context,
        Exception exception, ILogger logger)
    {
        if (exception is SecurityAuthorityUnavailableException)
        {
            logger.LogWarning("Security authority was unavailable for API request {TraceId}.", context.TraceIdentifier);
            return (StatusCodes.Status503ServiceUnavailable, new ServiceResponse
            {
                Error = new ServiceError
                {
                    Code = "SecurityAuthorityUnavailable",
                    Message = "The security authority is temporarily unavailable.",
                    ErrorId = context.TraceIdentifier
                }
            });
        }

        if (exception is BadHttpRequestException { StatusCode: >= 400 and < 500 } badRequest)
            return (badRequest.StatusCode, ErrorForStatus(context, badRequest.StatusCode));

        logger.LogError("API request {TraceId} failed with {ExceptionType}.",
            context.TraceIdentifier, exception.GetType().FullName);
        return (StatusCodes.Status500InternalServerError, ErrorForStatus(context, StatusCodes.Status500InternalServerError));
    }

    internal static ServiceResponse ErrorForStatus(HttpContext context, int status)
    {
        var (code, message) = status switch
        {
            400 => ("InvalidRequest", "The request is not valid for this operation."),
            401 => ("NotLoggedIn", "A valid bearer token is required."),
            403 => ("AccessDenied", "The bearer token does not grant access."),
            404 => ("EntityNotFound", "The requested resource was not found."),
            405 => ("MethodNotAllowed", "The request method is not allowed for this resource."),
            409 => ("Conflict", "The request conflicts with the current state."),
            413 => ("RequestTooLarge", "The request body exceeds the allowed size."),
            415 => ("UnsupportedMediaType", "The request body has an unsupported media type or encoding."),
            429 => ("TooManyRequests", "The request rate exceeds the allowed limit."),
            503 => ("ServiceUnavailable", "The service is temporarily unavailable."),
            >= 500 => ("InternalError", "An unexpected error occurred."),
            _ => ("RequestFailed", "The request could not be completed.")
        };
        return new ServiceResponse
        {
            Error = new ServiceError { Code = code, Message = message, ErrorId = status >= 500 ? context.TraceIdentifier : null }
        };
    }

    private static Task WriteAsync(HttpContext context, ServiceResponse response) =>
        context.Response.WriteAsJsonAsync(response, JSON.Defaults.Strict, context.RequestAborted);
}
