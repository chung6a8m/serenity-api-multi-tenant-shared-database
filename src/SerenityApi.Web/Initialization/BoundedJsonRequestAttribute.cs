using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;
using System.Buffers;
using System.Text.Json;

namespace SerenityApi.Initialization;

[AttributeUsage(AttributeTargets.Method)]
internal abstract class BoundedJsonRequestAttribute : JsonRequestAttribute, IActionModelConvention
{
    protected BoundedJsonRequestAttribute()
    {
        AllowForm = false;
        AllowQuery = false;
        AllowGet = false;
    }

    protected abstract int GetLimit(HttpContext context);

    public void Apply(ActionModel action)
    {
        var parameter = action.Parameters.Single(parameter => parameter.ParameterName == ParamName);
        // Advertise the request body while letting Serenity's JSON filter read the bounded stream.
        parameter.BindingInfo ??= new BindingInfo();
        parameter.BindingInfo.BindingSource = BindingSource.Body;
        parameter.BindingInfo.BinderType = typeof(ServiceEndpointNullModelBinder);
    }

    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType) ||
            !mediaType.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) ||
            (mediaType.Charset.HasValue && !HeaderUtilities.RemoveQuotes(mediaType.Charset).Equals("utf-8",
                StringComparison.OrdinalIgnoreCase)) || request.Headers.ContainsKey(HeaderNames.ContentEncoding))
        {
            context.Result = new StatusCodeResult(StatusCodes.Status415UnsupportedMediaType);
            return;
        }

        var limit = GetLimit(context.HttpContext);
        if (request.ContentLength > limit)
        {
            RejectTooLarge();
            return;
        }

        // Bound actual bytes before the Serenity action filter deserializes the body.
        var source = request.Body;
        var buffer = ArrayPool<byte>.Shared.Rent(limit + 1);
        var invoked = false;
        try
        {
            var length = await source.ReadAtLeastAsync(buffer.AsMemory(0, limit + 1), limit + 1,
                throwOnEndOfStream: false, cancellationToken: context.HttpContext.RequestAborted);
            if (length > limit)
            {
                RejectTooLarge();
                return;
            }

            using var boundedBody = new MemoryStream(buffer, 0, length, writable: false);
            request.Body = boundedBody;
            await base.OnActionExecutionAsync(context, () =>
            {
                if (!context.ActionArguments.TryGetValue(ParamName, out var body) || body is null)
                {
                    RejectBody();
                    return Task.FromResult(new ActionExecutedContext(context, context.Filters, context.Controller)
                    {
                        Canceled = true,
                        Result = context.Result
                    });
                }

                invoked = true;
                return next();
            });
        }
        catch (JsonException) when (!invoked)
        {
            RejectBody();
        }
        finally
        {
            request.Body = source;
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }

        void RejectTooLarge() => context.Result = new StatusCodeResult(StatusCodes.Status413PayloadTooLarge);

        void RejectBody() =>
            context.Result = new ResultWithStatus<ServiceResponse>(StatusCodes.Status400BadRequest,
                new ServiceResponse
                {
                    Error = new ServiceError { Code = "InvalidRequest", Message = "The request body is not valid for this operation." }
                });
    }
}
