using System.Data;
using System.Security.Claims;
using System.Text.Json;

namespace SerenityApi.Administration;

public sealed class AdministrationPermissionWriter
{
    private readonly AdministrationWriteGuard guard;
    private readonly AdministrationUserWriter users;
    private readonly AdministrationRoleWriter roles;

    internal AdministrationPermissionWriter(AdministrationWriteGuard guard, AdministrationUserWriter users,
        AdministrationRoleWriter roles)
    {
        this.guard = guard;
        this.users = users;
        this.roles = roles;
    }

    internal async Task<AdminUserVersionResponse> ReplaceUserPermissionsAsync(IUnitOfWork unit, ClaimsPrincipal caller,
        AdminUserPermissionUpdateRequest request, string correlation, CancellationToken cancellationToken)
    {
        var entries = request.Permissions;
        if (entries is null || entries.Length > AdminRequestLimits.MaximumAssociationCount || entries.Any(entry => entry is null))
            throw AdminRequestLimits.InvalidRequest();
        ValidateKeys(entries.Select(entry => entry.PermissionKey).ToArray());

        var actor = await guard.EnsureAsync(unit, caller, credentials: false, cancellationToken);
        var target = await AdministrationUserWriter.LockUserAsync(unit.Connection, request.UserId, request.Version, cancellationToken);
        users.ValidateTarget(actor, target);
        var stored = (await SqlMapper.QueryAsync<AdminPermissionOverride>(unit.Connection, """
            SELECT TOP (1001) PermissionKey, Granted FROM dbo.UserPermissions WITH (UPDLOCK, HOLDLOCK) WHERE UserId = @id;
            """, new { id = request.UserId }, cancellationToken: cancellationToken)).ToArray();
        if (stored.Length > AdminRequestLimits.MaximumAssociationCount)
            throw AdminRequestLimits.AssociationTooLarge();

        var current = stored.ToDictionary(entry => entry.PermissionKey, StringComparer.OrdinalIgnoreCase);
        var next = entries.ToDictionary(entry => entry.PermissionKey, StringComparer.OrdinalIgnoreCase);
        var removing = stored.Where(entry => !next.TryGetValue(entry.PermissionKey, out var replacement) ||
            replacement.Granted != entry.Granted).Select(entry => entry.PermissionKey).ToArray();
        var adding = entries.Where(entry => !current.TryGetValue(entry.PermissionKey, out var previous) ||
            previous.Granted != entry.Granted).ToArray();
        if (removing.Length == 0 && adding.Length == 0)
            return new(request.UserId, request.Version);

        var addingKeys = adding.Select(entry => entry.PermissionKey).ToArray();
        var changedKeys = removing.Union(addingKeys, StringComparer.OrdinalIgnoreCase).ToArray();
        actor.Grants.ValidateListed(addingKeys);
        actor.Grants.ValidateGrants(changedKeys);
        if (removing.Length != 0)
            await SqlMapper.ExecuteAsync(unit.Connection, """
                DELETE dbo.UserPermissions WHERE UserId = @id AND PermissionKey IN @removing;
                """, new { id = request.UserId, removing }, cancellationToken: cancellationToken);
        if (adding.Length != 0)
            await SqlMapper.ExecuteAsync(unit.Connection, """
                INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
                SELECT @id, PermissionKey, Granted FROM OPENJSON(@json)
                WITH (PermissionKey nvarchar(100) '$.PermissionKey', Granted bit '$.Granted');
                """, new { id = request.UserId, json = JsonSerializer.Serialize(adding) }, cancellationToken: cancellationToken);
        var changes = changedKeys.Select(key => new AdministrationAudit.PermissionChange(key,
            DirectState(current.GetValueOrDefault(key)), DirectState(next.GetValueOrDefault(key))));
        await AdministrationAudit.RecordAsync(unit.Connection, actor.Id, request.UserId, "UserPermissionUpdate",
            correlation, ["Permissions"], cancellationToken, changes);
        return await AdministrationUserWriter.ReadVersionAsync(unit.Connection, request.UserId, cancellationToken);
    }

    internal async Task<AdminRoleVersionResponse> ReplaceRolePermissionsAsync(IUnitOfWork unit, ClaimsPrincipal caller,
        AdminRolePermissionUpdateRequest request, string correlation, CancellationToken cancellationToken)
    {
        var keys = request.PermissionKeys ?? throw AdminRequestLimits.InvalidRequest();
        ValidateKeys(keys);

        var actor = await guard.EnsureAsync(unit, caller, credentials: false, cancellationToken);
        var role = await AdministrationRoleWriter.LockRoleAsync(unit.Connection, request.RoleId, request.Version, cancellationToken);
        var stored = (await SqlMapper.QueryAsync<string>(unit.Connection, """
            SELECT TOP (1001) PermissionKey FROM dbo.RolePermissions WITH (UPDLOCK, HOLDLOCK) WHERE RoleId = @id;
            """, new { id = request.RoleId }, cancellationToken: cancellationToken)).ToArray();
        if (stored.Length > AdminRequestLimits.MaximumAssociationCount)
            throw AdminRequestLimits.AssociationTooLarge();

        var adding = keys.Except(stored, StringComparer.OrdinalIgnoreCase).ToArray();
        var removing = stored.Except(keys, StringComparer.OrdinalIgnoreCase).ToArray();
        if (adding.Length == 0 && removing.Length == 0)
            return new(request.RoleId, request.Version);

        actor.Grants.ValidateListed(adding);
        roles.ValidateRoleSources(actor, [role.RoleName!], adding.Concat(removing));
        if (removing.Length != 0)
            await SqlMapper.ExecuteAsync(unit.Connection, """
                DELETE dbo.RolePermissions WHERE RoleId = @id AND PermissionKey IN @removing;
                """, new { id = request.RoleId, removing }, cancellationToken: cancellationToken);
        if (adding.Length != 0)
            await SqlMapper.ExecuteAsync(unit.Connection, """
                INSERT dbo.RolePermissions (RoleId, PermissionKey)
                SELECT @id, PermissionKey FROM OPENJSON(@json) WITH (PermissionKey nvarchar(100) '$');
                """, new { id = request.RoleId, json = JsonSerializer.Serialize(adding) }, cancellationToken: cancellationToken);
        var changes = adding.Select(key => new AdministrationAudit.PermissionChange(key, "Absent", "Grant"))
            .Concat(removing.Select(key => new AdministrationAudit.PermissionChange(key, "Grant", "Absent")));
        await AdministrationAudit.RecordAsync(unit.Connection, actor.Id, request.RoleId, "RolePermissionUpdate",
            correlation, ["PermissionKeys"], cancellationToken, changes);
        return await AdministrationRoleWriter.ReadVersionAsync(unit.Connection, request.RoleId, cancellationToken);
    }

    private static string DirectState(AdminPermissionOverride? permission) => permission?.Granted switch
    {
        true => "Grant",
        false => "Deny",
        null => "Inherit"
    };

    private static void ValidateKeys(string[] keys)
    {
        if (keys.Length > AdminRequestLimits.MaximumAssociationCount ||
            keys.Any(key => string.IsNullOrWhiteSpace(key) || key.Length > 100) ||
            keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != keys.Length)
            throw AdminRequestLimits.InvalidRequest();
    }
}
