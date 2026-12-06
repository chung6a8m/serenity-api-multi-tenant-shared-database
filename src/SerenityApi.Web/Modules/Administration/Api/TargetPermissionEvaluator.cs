using Serenity.Extensions;
using SerenityApi.AppServices;
using System.Security.Claims;

namespace SerenityApi.Administration;

public sealed class TargetPermissionEvaluator(ITwoLevelCache cache, ISqlConnections connections,
    ITypeSource typeSource, IOptions<PermissionServiceOptions> options, IPermissionKeyLister catalog)
{
    private readonly RolePermissionService rolePermissions = new(cache, connections, typeSource);

    internal IPermissionService ForPrincipal(ClaimsPrincipal subject) =>
        new IsolatedPermissionService(cache, connections, typeSource, new FixedUserAccessor(subject), rolePermissions, options);

    internal IPermissionGrantValidator GrantPolicy(ClaimsPrincipal subject, IPermissionService permissions,
        IOptions<PermissionGrantOptions> grants, ITextLocalizer localizer, IUserGrantedPermissionsProvider provider) =>
        new PermissionGrantValidator(permissions, new FixedUserAccessor(subject), grants, options,
            cache.Memory, typeSource, localizer, provider, catalog);

    internal string[] RetainedPermissions(int userId)
    {
        using var connection = connections.NewFor<UserRow>();
        var row = connection.TryById<UserRow>(userId, query => query.Select(UserRow.Fields.UserId, UserRow.Fields.Username));
        if (row?.Username is null)
            return [];

        var assigned = SqlMapper.Query<string>(connection, """
            SELECT PermissionKey FROM dbo.UserPermissions WHERE UserId = @userId
            UNION
            SELECT permission.PermissionKey FROM dbo.UserRoles membership
                INNER JOIN dbo.RolePermissions permission ON membership.RoleId = permission.RoleId
                WHERE membership.UserId = @userId;
            """, new { userId });
        return Evaluate(row, assigned.Concat(catalog.ListPermissionKeys(includeRoles: false)));
    }

    internal string[] Evaluate(UserRow row, IEnumerable<string> candidateKeys)
    {
        var subject = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, row.UserId!.Value.ToInvariant()),
             new Claim(ClaimTypes.Name, row.Username!)], "AdministrationTarget"));
        var evaluator = ForPrincipal(subject);
        return candidateKeys.Distinct(StringComparer.OrdinalIgnoreCase).Where(evaluator.HasPermission)
            .Order(StringComparer.Ordinal).ToArray();
    }

    private sealed class IsolatedPermissionService(ITwoLevelCache cache, ISqlConnections connections, ITypeSource types,
        IUserAccessor user, IRolePermissionService roles, IOptions<PermissionServiceOptions> options)
        : BasePermissionService<UserPermissionRow, UserRoleRow>(cache, connections, types, user, roles, options: options)
    {
        private IDictionary<string, bool>? direct;
        private IEnumerable<string>? memberships;

        protected override IDictionary<string, bool> GetCachedUserPermissions(ClaimsPrincipal user) =>
            direct ??= LoadUserPermissions(user);
        protected override IEnumerable<string> GetCachedUserRoles(ClaimsPrincipal user) =>
            memberships ??= LoadUserRoles(user);
    }

    private sealed record FixedUserAccessor(ClaimsPrincipal User) : IUserAccessor;
}
