using Microsoft.Extensions.Caching.Memory;
using Serenity.Extensions;
using SerenityApi.AppServices;
using SerenityApi.Authentication;
using SerenityApi.Lookups;
using System.Data;

namespace SerenityApi.Administration;

public sealed class AdministrationReader(IPermissionKeyLister permissionKeys, IPermissionGrantValidator grants,
    IMemoryCache memoryCache, ITypeSource types, ITextLocalizer localizer, TargetPermissionEvaluator evaluator)
{
    private const string UserProjection = "u.UserId, u.Username, u.DisplayName, u.Email, CAST(u.IsActive AS bit) IsActive, u.Version";
    private const string RoleLookupProjection = $"r.{nameof(RoleRow.RoleId)}, r.{nameof(RoleRow.RoleName)}";
    private const string RoleProjection = RoleLookupProjection + ", r.Version";
    private const string RoleSearchSource = "dbo.Roles r WHERE (@search IS NULL OR CHARINDEX(@search, r.RoleName) > 0)";
    private static readonly HashSet<string> UserSort = new(["UserId", "Username", "DisplayName", "Email", "IsActive"], StringComparer.Ordinal);
    private static readonly HashSet<string> RoleSort = new(["RoleId", "RoleName"], StringComparer.Ordinal);

    internal Task<AdminPage<AdminUser>> ListUsersAsync(IDbConnection connection, AdminUserListRequest request,
        CancellationToken cancellationToken)
    {
        var (skip, take, search) = AdminRequestLimits.Page(request.Skip, request.Take, request.Search);
        if (request.RoleId is { } roleId)
            AdminRequestLimits.RequirePositive(roleId);
        var sort = Sort(request.Sort, UserSort, "u", "Username", "UserId");
        const string source = """
            dbo.Users u WHERE (@search IS NULL OR CHARINDEX(@search, u.Username) > 0
                OR CHARINDEX(@search, u.DisplayName) > 0 OR CHARINDEX(@search, u.Email) > 0)
                AND (@IsActive IS NULL OR u.IsActive = @IsActive)
                AND (@RoleId IS NULL OR EXISTS(SELECT 1 FROM dbo.UserRoles WHERE UserId = u.UserId AND RoleId = @RoleId))
            """;
        return ReadPageAsync<AdminUser>(connection, UserProjection, source, sort,
            new { skip, takePlusOne = take + 1, search, request.IsActive, request.RoleId }, skip, take, cancellationToken);
    }

    internal async Task<AdminUserRetrieveResponse> RetrieveUserAsync(IDbConnection connection, int id, CancellationToken cancellationToken)
    {
        AdminRequestLimits.RequirePositive(id);
        var rows = await SqlMapper.QueryAsync<AdminUser>(connection, $"SELECT {UserProjection} FROM dbo.Users u WHERE u.UserId = @id",
            new { id }, cancellationToken: cancellationToken);
        return new(rows.SingleOrDefault() ?? throw AdminRequestLimits.MissingEntity());
    }

    internal Task<AdminPage<AdminRole>> ListRolesAsync(IDbConnection connection, AdminPageRequest request,
        CancellationToken cancellationToken)
    {
        var (skip, take, search) = AdminRequestLimits.Page(request.Skip, request.Take, request.Search);
        var sort = Sort(request.Sort, RoleSort, "r", "RoleName", "RoleId");
        return ReadPageAsync<AdminRole>(connection, RoleProjection, RoleSearchSource,
            sort, new { skip, takePlusOne = take + 1, search }, skip, take, cancellationToken);
    }

    internal async Task<LookupPage<AdminRoleLookupItem>> LookupRolesAsync(IDbConnection connection, LookupQuery query,
        CancellationToken cancellationToken)
    {
        var (search, skip, take) = query;
        var sort = Sort(null, RoleSort, "r", nameof(RoleRow.RoleName), nameof(RoleRow.RoleId));
        var rows = await ReadPageRowsAsync<AdminRoleLookupItem>(connection, RoleLookupProjection, RoleSearchSource, sort,
            new { skip, takePlusOne = take + 1, search }, cancellationToken);
        return new(rows.Take(take).ToArray(), skip, take, rows.Length > take);
    }

    internal static Task<AdminRoleLookupItem[]> ReadRoleReferenceAsync(IDbConnection connection,
        CancellationToken cancellationToken) =>
        SecurityAuthorityUnavailableException.ReadAsync(async () =>
        {
            // A statement-scoped shared table lock prevents mixed versions and phantoms
            // even when the database has neither snapshot isolation nor RCSI enabled.
            connection.SetCommandTimeout(5);
            var rows = (await SqlMapper.QueryAsync<AdminRoleLookupItem>(connection, $"""
                SELECT TOP ({AdminRoleReference.MaximumRows + 1}) {RoleLookupProjection}
                FROM dbo.Roles r WITH (TABLOCK, HOLDLOCK)
                ORDER BY r.RoleName ASC, r.RoleId ASC;
                """, cancellationToken: cancellationToken)).ToArray();
            if (rows.Any(row => row.RoleId <= 0))
                throw new InvalidOperationException("The role reference catalog contains an invalid identifier.");
            return rows;
        });

    internal async Task<AdminRoleRetrieveResponse> RetrieveRoleAsync(IDbConnection connection, int id, CancellationToken cancellationToken)
    {
        AdminRequestLimits.RequirePositive(id);
        var rows = await SqlMapper.QueryAsync<AdminRole>(connection, $"SELECT {RoleProjection} FROM dbo.Roles r WHERE r.RoleId = @id",
            new { id }, cancellationToken: cancellationToken);
        return new(rows.SingleOrDefault() ?? throw AdminRequestLimits.MissingEntity());
    }

    internal async Task<AdminUserRoleListResponse> ListUserRolesAsync(IDbConnection connection, int id,
        CancellationToken cancellationToken)
    {
        var rows = await ReadAssociationAsync(connection, id, """
            SELECT TOP (1001) owner.Version, membership.RoleId AS ItemId
            FROM dbo.Users owner WITH (HOLDLOCK)
            LEFT JOIN dbo.UserRoles membership ON owner.UserId = membership.UserId
            WHERE owner.UserId = @id ORDER BY membership.RoleId;
            """, cancellationToken);
        return new(id, rows[0].Version, rows.Select(row => row.ItemId).OfType<int>().ToArray());
    }

    internal async Task<AdminUserPermissionListResponse> ListUserPermissionsAsync(IDbConnection connection, int id,
        CancellationToken cancellationToken)
    {
        var rows = await ReadAssociationAsync(connection, id, """
            SELECT TOP (1001) owner.Version, permission.PermissionKey, permission.Granted
            FROM dbo.Users owner WITH (HOLDLOCK)
            LEFT JOIN dbo.UserPermissions permission ON owner.UserId = permission.UserId
            WHERE owner.UserId = @id ORDER BY permission.PermissionKey COLLATE Latin1_General_100_BIN2;
            """, cancellationToken);
        return new(id, rows[0].Version, rows.Where(row => row.PermissionKey is not null)
            .Select(row => new AdminUserPermission(row.PermissionKey!, row.Granted!.Value)).ToArray());
    }

    internal async Task<AdminUserRolePermissionsResponse> ListRoleDerivedPermissionsAsync(IDbConnection connection, int id,
        CancellationToken cancellationToken)
    {
        var rows = await ReadAssociationAsync(connection, id, """
            SELECT TOP (1001) owner.Version, derived.PermissionKey
            FROM dbo.Users owner WITH (HOLDLOCK)
            OUTER APPLY (
                SELECT DISTINCT permission.PermissionKey
                FROM dbo.UserRoles membership
                INNER JOIN dbo.RolePermissions permission ON membership.RoleId = permission.RoleId
                WHERE membership.UserId = owner.UserId
            ) derived
            WHERE owner.UserId = @id ORDER BY derived.PermissionKey COLLATE Latin1_General_100_BIN2;
            """, cancellationToken);
        return new(id, rows[0].Version, rows.Select(row => row.PermissionKey).OfType<string>().ToArray());
    }

    internal async Task<AdminRolePermissionListResponse> ListRolePermissionsAsync(IDbConnection connection, int id,
        CancellationToken cancellationToken)
    {
        var rows = await ReadAssociationAsync(connection, id, """
            SELECT TOP (1001) owner.Version, permission.PermissionKey
            FROM dbo.Roles owner WITH (HOLDLOCK)
            LEFT JOIN dbo.RolePermissions permission ON owner.RoleId = permission.RoleId
            WHERE owner.RoleId = @id ORDER BY permission.PermissionKey COLLATE Latin1_General_100_BIN2;
            """, cancellationToken);
        return new(id, rows[0].Version, rows.Select(row => row.PermissionKey).OfType<string>().ToArray());
    }

    internal async Task<AdminUserEffectiveResponse> ReadEffectiveAsync(IDbConnection connection, int id,
        CancellationToken cancellationToken)
    {
        AdminRequestLimits.RequirePositive(id);
        var rows = await SqlMapper.QueryAsync<UserRow>(connection, """
            SELECT UserId, Username, IsActive, Source, Version FROM dbo.Users WHERE UserId = @id;
            """, new { id }, cancellationToken: cancellationToken);
        var owner = rows.SingleOrDefault() ?? throw AdminRequestLimits.MissingEntity();
        var active = owner.IsActive == 1;
        var permissions = active && UserCredentials.IsLocalSource(owner.Source)
            ? evaluator.Evaluate(owner, permissionKeys.ListPermissionKeys(includeRoles: false)) : [];
        return new(id, active, permissions, owner.Version!.Value);
    }

    internal AdminPage<AdminPermissionInfo> ListPermissionKeys(AdminPermissionListRequest request)
    {
        var (skip, take, search) = AdminRequestLimits.Page(request.Skip, request.Take, request.Search);
        var implied = BasePermissionService.GetImplicitPermissions(memoryCache, types);
        var keys = permissionKeys.ListPermissionKeys(includeRoles: false)
            .Select(key => (Key: key, Title: FindPermissionTitle(key) ?? key))
            .Where(item => search is null || item.Key.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.Title.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        var entities = keys.Skip(skip).Take(take)
            .Select(item => DescribePermission(item.Key, item.Title, implied)).ToArray();
        return new(entities, skip, take, skip + entities.Length < keys.Length, keys.Length);
    }

    internal AdminPermissionTreeResponse ReadPermissionTree()
    {
        var implied = BasePermissionService.GetImplicitPermissions(memoryCache, types);
        var roots = AdministrationPermissionTreeBuilder.Build(permissionKeys.ListPermissionKeys(includeRoles: false),
            FindPermissionTitle, (key, title) => DescribePermission(key, title, implied));
        return new(roots);
    }

    private string? FindPermissionTitle(string key) => localizer.TryGet("Permission." + key);

    private AdminPermissionInfo DescribePermission(string key, string title, IDictionary<string, HashSet<string>> implied)
    {
        var split = key.LastIndexOf(':');
        return new(key, title, split < 0 ? "" : key[..split],
            implied.TryGetValue(key, out var children) ? children.Order(StringComparer.Ordinal).ToArray() : [],
            grants.GetDenial(key) is null);
    }

    private static async Task<AdminPage<T>> ReadPageAsync<T>(IDbConnection connection, string projection, string source,
        string sort, object parameters, int skip, int take, CancellationToken cancellationToken)
    {
        var rows = await ReadPageRowsAsync<T>(connection, projection, source, sort, parameters, cancellationToken);
        var count = (await SqlMapper.QueryAsync<int>(connection, $"SELECT COUNT(*) FROM {source}",
            parameters, cancellationToken: cancellationToken)).Single();
        return new(rows.Take(take).ToArray(), skip, take, rows.Length > take, count);
    }

    private static async Task<T[]> ReadPageRowsAsync<T>(IDbConnection connection, string projection, string source,
        string sort, object parameters, CancellationToken cancellationToken) =>
        (await SqlMapper.QueryAsync<T>(connection, $"""
            SELECT {projection} FROM {source}
            ORDER BY {sort} OFFSET @skip ROWS FETCH NEXT @takePlusOne ROWS ONLY;
            """, parameters, cancellationToken: cancellationToken)).ToArray();

    private static async Task<AssociationRow[]> ReadAssociationAsync(IDbConnection connection, int id, string query,
        CancellationToken cancellationToken)
    {
        AdminRequestLimits.RequirePositive(id);
        var rows = (await SqlMapper.QueryAsync<AssociationRow>(connection, query, new { id },
            cancellationToken: cancellationToken)).ToArray();
        if (rows.Length == 0)
            throw AdminRequestLimits.MissingEntity();
        if (rows.Length > AdminRequestLimits.MaximumAssociationCount)
            throw AdminRequestLimits.AssociationTooLarge();
        return rows;
    }

    private static string Sort(string[]? specifications, HashSet<string> allowed, string alias, string fallback, string id)
    {
        specifications ??= [fallback];
        if (specifications.Length > 3)
            throw AdminRequestLimits.InvalidRequest();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var columns = new List<string>();
        foreach (var sort in specifications)
        {
            if (string.IsNullOrEmpty(sort))
                throw AdminRequestLimits.InvalidRequest();
            var descending = sort.EndsWith(" desc", StringComparison.OrdinalIgnoreCase);
            var key = descending ? sort[..^5] : sort;
            if (!allowed.Contains(key) || !keys.Add(key))
                throw AdminRequestLimits.InvalidRequest();
            columns.Add(alias + "." + key + (descending ? " DESC" : " ASC"));
        }
        if (!keys.Contains(id))
            columns.Add(alias + "." + id + " ASC");
        return string.Join(", ", columns);
    }

    private sealed class AssociationRow
    {
        public Guid Version { get; init; }
        public int? ItemId { get; init; }
        public string? PermissionKey { get; init; }
        public bool? Granted { get; init; }
    }
}
