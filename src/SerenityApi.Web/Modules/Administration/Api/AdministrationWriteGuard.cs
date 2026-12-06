using SerenityApi.Authentication;
using Serenity.Extensions;
using OpenIddict.Abstractions;
using System.Security.Claims;

namespace SerenityApi.Administration;

internal sealed class AdministrationWriteGuard(TargetPermissionEvaluator evaluator, TimeProvider clock,
    IOptions<PermissionGrantOptions> grantOptions, ITextLocalizer localizer, IUserGrantedPermissionsProvider granted)
{
    internal static void LockAdministration(IUnitOfWork unitOfWork)
    {
        var connection = unitOfWork.Connection;
        connection.EnsureOpen();
        if (!unitOfWork.HasStartedTransaction || connection.GetCurrentActualTransaction() is null)
            throw new InvalidOperationException("Administration mutations require a SQL transaction.");
        SqlMapper.Execute(connection, """
            DECLARE @result int;
            EXEC @result = sp_getapplock @Resource = N'SerenityApi.Administration',
                @LockMode = N'Exclusive', @LockOwner = N'Transaction';
            IF @result < 0 THROW 51021, 'Could not acquire the administration transaction lock.', 1;
            """);
    }

    internal sealed record Actor(int Id, IPermissionService Permissions, IPermissionGrantValidator Grants)
    {
        internal void RequireCredentials()
        {
            if (!Permissions.HasPermission(PermissionKeys.Credentials))
                throw AccessDenied();
        }
    }

    internal async Task<Actor> EnsureAsync(IUnitOfWork unitOfWork, ClaimsPrincipal caller, bool credentials,
        CancellationToken cancellationToken)
    {
        if (!caller.HasScope(ProofAuthentication.AdministrationReadScope) ||
            !caller.HasScope(ProofAuthentication.AdministrationWriteScope))
            throw AccessDenied();
        LockAdministration(unitOfWork);
        await WarehouseWriteGuard.EnsureAsync(unitOfWork, caller, clock, cancellationToken);
        await SecurityAuthorityUnavailableException.ReadAsync(async () =>
        {
            return (await SqlMapper.QueryAsync<long>(unitOfWork.Connection,
                "SELECT Generation FROM dbo.PermissionGeneration WITH (HOLDLOCK) WHERE Id = 1",
                cancellationToken: cancellationToken)).Single();
        });
        var permissions = evaluator.ForPrincipal(caller);
        if (!permissions.HasPermission(PermissionKeys.Security) ||
            (credentials && !permissions.HasPermission(PermissionKeys.Credentials)))
            throw AccessDenied();
        var actorId = int.Parse(caller.FindFirstValue(ClaimTypes.NameIdentifier)!, System.Globalization.CultureInfo.InvariantCulture);
        return new(actorId, permissions, evaluator.GrantPolicy(caller, permissions, grantOptions, localizer, granted));
    }

    private static ValidationError AccessDenied() =>
        new("AccessDenied", null, "The requested administration operation is forbidden.");
}
