using Microsoft.AspNetCore.Mvc.Filters;

namespace SerenityApi.Administration;

public abstract class AdministrationMutationEndpoint : ServiceEndpoint
{
    private bool awaitingCommit;
    private bool committed;

    protected Result<T> ConfirmCommit<T>(IUnitOfWork unitOfWork, T result)
    {
        awaitingCommit = true;
        unitOfWork.OnCommit += () => committed = true;
        return new Result<T>(result);
    }

    protected override async Task OnActionExecutedAsync(ActionExecutedContext context)
    {
        await base.OnActionExecutedAsync(context);
        if (awaitingCommit && context.Exception is null && !committed)
            throw new InvalidOperationException("The administration transaction did not confirm its commit.");
    }
}
