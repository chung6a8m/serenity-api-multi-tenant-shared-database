using Microsoft.Data.SqlClient;
using Serenity.Extensions;
using System.Data;
using System.Security.Claims;

namespace SerenityApi.Administration;

public sealed class AdministrationRoleWriter
{
    private readonly AdministrationWriteGuard guard;
    private readonly AdministrationUserWriter userWriter;
    private readonly ITwoLevelCache cache;
    private readonly ITypeSource types;
    private readonly AdminRoleReference reference;

    internal AdministrationRoleWriter(AdministrationWriteGuard guard, AdministrationUserWriter userWriter,
        ITwoLevelCache cache, ITypeSource types, AdminRoleReference reference)
    {
        this.guard = guard;
        this.userWriter = userWriter;
        this.cache = cache;
        this.types = types;
        this.reference = reference;
    }

    internal async Task<AdminRoleVersionResponse> CreateAsync(IUnitOfWork unit, ClaimsPrincipal caller,
        AdminRoleCreateRequest request, string correlation, CancellationToken cancellationToken)
    {
        var actor = await guard.EnsureAsync(unit, caller, credentials: false, cancellationToken);
        var name = NormalizeName(request.RoleName);
        ValidateRoleSources(actor, [name], []);
        int id;
        try
        {
            id = (await SqlMapper.QueryAsync<int>(unit.Connection, """
                INSERT dbo.Roles (RoleName) VALUES (@name);
                SELECT CONVERT(int, SCOPE_IDENTITY());
                """, new { name }, cancellationToken: cancellationToken)).Single();
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            throw DuplicateRoleName();
        }

        await AdministrationAudit.RecordAsync(unit.Connection, actor.Id, id, "RoleCreate", correlation, ["RoleName"], cancellationToken);
        unit.OnCommit += reference.Invalidate;
        return await ReadVersionAsync(unit.Connection, id, cancellationToken);
    }

    internal async Task<AdminRoleVersionResponse> UpdateAsync(IUnitOfWork unit, ClaimsPrincipal caller,
        AdminRoleUpdateRequest request, string correlation, CancellationToken cancellationToken)
    {
        var actor = await guard.EnsureAsync(unit, caller, credentials: false, cancellationToken);
        var role = await LockRoleAsync(unit.Connection, request.RoleId, request.Version, cancellationToken);
        var name = NormalizeName(request.Entity?.RoleName);
        if (name == role.RoleName)
            return new(request.RoleId, request.Version);

        var raw = await ReadRoleGrantsAsync(unit.Connection, [request.RoleId], cancellationToken);
        ValidateRoleSources(actor, [role.RoleName!, name], raw);
        try
        {
            var affected = await SqlMapper.ExecuteAsync(unit.Connection, """
                UPDATE dbo.Roles SET RoleName = @name WHERE RoleId = @id AND Version = @version;
                """, new { name, id = request.RoleId, version = request.Version }, cancellationToken: cancellationToken);
            if (affected != 1)
                throw VersionConflict();
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            throw DuplicateRoleName();
        }

        await AdministrationAudit.RecordAsync(unit.Connection, actor.Id, request.RoleId, "RoleUpdate", correlation,
            ["RoleName"], cancellationToken);
        unit.OnCommit += reference.Invalidate;
        return await ReadVersionAsync(unit.Connection, request.RoleId, cancellationToken);
    }

    internal async Task<ServiceResponse> DeleteAsync(IUnitOfWork unit, ClaimsPrincipal caller, AdminRoleDeleteRequest request,
        string correlation, CancellationToken cancellationToken)
    {
        var actor = await guard.EnsureAsync(unit, caller, credentials: false, cancellationToken);
        var role = await LockRoleAsync(unit.Connection, request.RoleId, request.Version, cancellationToken);
        var raw = await ReadRoleGrantsAsync(unit.Connection, [request.RoleId], cancellationToken);
        ValidateRoleSources(actor, [role.RoleName!], raw);
        try
        {
            await SqlMapper.ExecuteAsync(unit.Connection, """
                DELETE FROM dbo.RolePermissions WHERE RoleId = @id;
                DELETE FROM dbo.Roles WHERE RoleId = @id;
                """, new { id = request.RoleId }, cancellationToken: cancellationToken);
        }
        catch (SqlException exception) when (exception.Number == 547)
        {
            throw new ValidationError("RoleInUse", null, "Remove role memberships before deleting the role.");
        }

        await AdministrationAudit.RecordAsync(unit.Connection, actor.Id, request.RoleId, "RoleDelete", correlation, [], cancellationToken);
        unit.OnCommit += reference.Invalidate;
        return new ServiceResponse();
    }

    internal async Task<AdminUserVersionResponse> ReplaceUserRolesAsync(IUnitOfWork unit, ClaimsPrincipal caller,
        AdminUserRoleUpdateRequest request, string correlation, CancellationToken cancellationToken)
    {
        var roleIds = request.RoleIds;
        if (roleIds is null || roleIds.Length > AdminRequestLimits.MaximumAssociationCount ||
            roleIds.Any(id => id <= 0) || roleIds.Distinct().Count() != roleIds.Length)
            throw AdminRequestLimits.InvalidRequest();

        var actor = await guard.EnsureAsync(unit, caller, credentials: false, cancellationToken);
        var target = await AdministrationUserWriter.LockUserAsync(unit.Connection, request.UserId, request.Version, cancellationToken);
        userWriter.ValidateTarget(actor, target);
        var current = (await SqlMapper.QueryAsync<int>(unit.Connection, """
            SELECT TOP (1001) RoleId FROM dbo.UserRoles WITH (UPDLOCK, HOLDLOCK) WHERE UserId = @id;
            """, new { id = request.UserId }, cancellationToken: cancellationToken)).ToArray();
        if (current.Length > AdminRequestLimits.MaximumAssociationCount)
            throw AdminRequestLimits.AssociationTooLarge();

        var adding = roleIds.Except(current).ToArray();
        var removing = current.Except(roleIds).ToArray();
        var changed = adding.Concat(removing).ToArray();
        if (changed.Length == 0)
            return new(request.UserId, request.Version);

        var names = (await SqlMapper.QueryAsync<string>(unit.Connection,
            "SELECT RoleName FROM dbo.Roles WITH (HOLDLOCK) WHERE RoleId IN @changed;",
            new { changed }, cancellationToken: cancellationToken)).ToArray();
        if (names.Length != changed.Length)
            throw AdminRequestLimits.InvalidRequest();
        ValidateRoleSources(actor, names, await ReadRoleGrantsAsync(unit.Connection, changed, cancellationToken));

        if (removing.Length != 0)
            await SqlMapper.ExecuteAsync(unit.Connection, "DELETE FROM dbo.UserRoles WHERE UserId = @id AND RoleId IN @removing;",
                new { id = request.UserId, removing }, cancellationToken: cancellationToken);
        if (adding.Length != 0)
            await SqlMapper.ExecuteAsync(unit.Connection, """
                INSERT dbo.UserRoles (UserId, RoleId) SELECT @id, RoleId FROM dbo.Roles WHERE RoleId IN @adding;
                """, new { id = request.UserId, adding }, cancellationToken: cancellationToken);

        await AdministrationAudit.RecordAsync(unit.Connection, actor.Id, request.UserId, "UserRoleUpdate", correlation,
            ["RoleIds"], cancellationToken);
        return await AdministrationUserWriter.ReadVersionAsync(unit.Connection, request.UserId, cancellationToken);
    }

    internal void ValidateRoleSources(AdministrationWriteGuard.Actor actor, IEnumerable<string> names, IEnumerable<string> raw)
    {
        var implications = BasePermissionService.GetImplicitPermissions(cache.Memory, types);
        var virtualSources = names.Select(name => "Role:" + name).Where(key => implications.ContainsKey(key));
        // Feed the validator the sources. Its one-level implications remain its responsibility.
        actor.Grants.ValidateGrants(raw.Concat(virtualSources).Distinct(StringComparer.OrdinalIgnoreCase));
    }

    internal static async Task<RoleRow> LockRoleAsync(IDbConnection connection, int id, Guid version, CancellationToken cancellationToken)
    {
        AdminRequestLimits.RequirePositive(id);
        if (version == Guid.Empty)
            throw AdminRequestLimits.InvalidRequest();
        var rows = await SqlMapper.QueryAsync<RoleRow>(connection, """
            SELECT RoleId, RoleName, Version FROM dbo.Roles WITH (UPDLOCK, HOLDLOCK) WHERE RoleId = @id;
            """, new { id }, cancellationToken: cancellationToken);
        var role = rows.SingleOrDefault() ?? throw AdminRequestLimits.MissingEntity();
        if (role.Version != version)
            throw VersionConflict();
        return role;
    }

    internal static Task<IEnumerable<string>> ReadRoleGrantsAsync(IDbConnection connection, int[] ids,
        CancellationToken cancellationToken) => SqlMapper.QueryAsync<string>(connection,
            "SELECT DISTINCT PermissionKey FROM dbo.RolePermissions WHERE RoleId IN @ids;",
            new { ids }, cancellationToken: cancellationToken);

    internal static async Task<AdminRoleVersionResponse> ReadVersionAsync(IDbConnection connection, int id,
        CancellationToken cancellationToken) => new(id, (await SqlMapper.QueryAsync<Guid>(connection,
        "SELECT Version FROM dbo.Roles WHERE RoleId = @id;", new { id }, cancellationToken: cancellationToken)).Single());

    private static string NormalizeName(string? value) => value?.Trim() is { Length: > 0 and <= 100 } name
        ? name : throw AdminRequestLimits.InvalidRequest();

    private static ValidationError DuplicateRoleName() =>
        new("DuplicateRoleName", null, "This role name is already in use.");

    private static ValidationError VersionConflict() =>
        new("AdministrationVersionConflict", null, "The role changed. Reload it before submitting another command.");
}
