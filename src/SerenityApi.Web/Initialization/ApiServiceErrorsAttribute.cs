using Microsoft.AspNetCore.Mvc.Filters;
using SerenityApi.Authentication;

namespace SerenityApi.Initialization;

// Runs before the default ServiceEndpoint exception filter and also on resource-filter short circuits.
internal sealed class ApiServiceErrorsAttribute : ExceptionFilterAttribute, IAsyncAlwaysRunResultFilter
{
    public ApiServiceErrorsAttribute() => Order = 1;

    public override void OnException(ExceptionContext context)
    {
        if (context.HttpContext.RequestAborted.IsCancellationRequested)
            return;

        var status = StatusCodes.Status400BadRequest;
        ServiceResponse response;
        if (context.Exception is ValidationError validation)
        {
            status = validation.ErrorCode switch
            {
                "EntityNotFound" => StatusCodes.Status404NotFound,
                "AccessDenied" or "PermissionGrantDenied" or "ProtectedAccount" or "SelfMutationDenied" => StatusCodes.Status403Forbidden,
                "WarehouseVersionConflict" or "DuplicateWarehouseCode" or "AssociationSetTooLarge"
                    or "AdministrationVersionConflict" or "DuplicateUsername" or "UserInUse" or "LastActiveSuperAdmin"
                    or "RoleInUse" or "DuplicateRoleName" or "ReferenceCatalogTooLarge" => StatusCodes.Status409Conflict,
                _ => status
            };
            response = validation.ConvertToResponse<ServiceResponse>(context.HttpContext);
            if (response.Error is not null)
                response.Error.Details = null;
        }
        else
        {
            var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<ApiServiceErrorsAttribute>>();
            (status, response) = ApiHttpBoundary.ErrorForException(context.HttpContext, context.Exception, logger);
        }

        context.Result = new ResultWithStatus<ServiceResponse>(status, response);
        context.ExceptionHandled = true;
    }

    public Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        var serviceResult = context.Result as ResultWithStatus<ServiceResponse>;
        var status = serviceResult?.StatusCode ?? context.HttpContext.Response.StatusCode;
        var response = serviceResult?.Data ?? (context.Result as Result<ServiceResponse>)?.Data;
        if (status == StatusCodes.Status400BadRequest &&
            response?.Error?.Code is "NotLoggedIn" or "AccessDenied")
        {
            context.Result = response.Error.Code == "NotLoggedIn"
                ? ApiBearer.InvalidTokenChallenge()
                : new ResultWithStatus<ServiceResponse>(StatusCodes.Status403Forbidden, response);
        }

        return next();
    }
}
