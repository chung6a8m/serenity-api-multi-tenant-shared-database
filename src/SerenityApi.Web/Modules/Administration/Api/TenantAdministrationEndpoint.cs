using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.Data.SqlClient;
using SerenityApi.Authentication;
using SerenityApi.Initialization;
using SerenityApi.Lookups;
using System.Data;

namespace SerenityApi.Administration;

[Route("api/v2/Administration")]
[ApiExplorerSettings(IgnoreApi = true)]
[EnableCors(ProofAuthentication.WebProbeCorsPolicy)]
[DefaultConnection]
[Authorize(Policy = TenantProof.Policy)]
[TenantProof.TenantProofEndpoint]
[ServiceAuthorize(TenantPermissions.Admin)]
[IgnoreAntiforgeryToken]
[ApiServiceErrors]
public sealed class TenantAdministrationEndpoint(ITenantContext tenant, TimeProvider clock) : AdministrationMutationEndpoint
{
    [HttpPost("Role/List"), AdminJsonRequest]
    public async Task<ActionResult<TenantRolePage>> ListRoles(IUnitOfWork unitOfWork, TenantAdminPage request, CancellationToken cancellationToken)
    {
        var (skip, take) = Page(request);
        var connection = await AuthorizeAsync(unitOfWork, cancellationToken);
        var roles = await new TenantRoleCatalog(tenant.TenantId).ReadAsync(connection, null, skip, take + 1, cancellationToken);
        return new Result<TenantRolePage>(new(roles.Take(take).ToArray(), roles.Length > take));
    }

    [HttpPost("Role/Lookup"), AdminJsonRequest]
    public async Task<ActionResult<TenantRoleLookupResponse>> LookupRoles(IUnitOfWork unitOfWork, AdminRoleLookupRequest request,
        CancellationToken cancellationToken)
    {
        var connection = await AuthorizeAsync(unitOfWork, cancellationToken);
        var page = await LookupExecutor.ReadAsync<TenantRoleItem>(new TenantRoleCatalog(tenant.TenantId), connection,
            request.Search, request.Skip, request.Take, int.MaxValue, InvalidRequest, cancellationToken);
        return new Result<TenantRoleLookupResponse>(new(page.Entities, page.Skip, page.Take, page.More));
    }

    [HttpPost("Role/Reference"), AdminJsonRequest]
    public async Task<ActionResult<TenantRoleReferenceResponse>> ReferenceRoles(IUnitOfWork unitOfWork, AdminRoleReferenceRequest request,
        CancellationToken cancellationToken)
    {
        if (request.KnownRevision is { } known && (known.Length != 64 || !known.All(Uri.IsHexDigit)))
            throw InvalidRequest();

        var connection = await AuthorizeAsync(unitOfWork, cancellationToken);
        var reference = await new TenantRoleCatalog(tenant.TenantId).ReadReferenceAsync(connection, request.KnownRevision, cancellationToken);
        return new Result<TenantRoleReferenceResponse>(reference);
    }

    [HttpPost("Membership/List"), AdminJsonRequest]
    public async Task<ActionResult<TenantMemberPage>> ListMembers(IUnitOfWork unitOfWork, TenantAdminPage request, CancellationToken cancellationToken)
    {
        var (skip, take) = Page(request);
        var connection = await AuthorizeAsync(unitOfWork, cancellationToken);
        var users = await SqlMapper.QueryAsync<TenantMemberItem>(connection, """
            SELECT m.UserId, u.DisplayName, m.IsActive FROM dbo.TenantMemberships m
            JOIN dbo.Users u ON u.UserId = m.UserId WHERE m.TenantId = @tenantId
            ORDER BY m.UserId OFFSET @skip ROWS FETCH NEXT @take ROWS ONLY;
            """, new { tenantId = tenant.TenantId, skip, take = take + 1 }, cancellationToken: cancellationToken);
        return new Result<TenantMemberPage>(new(users.Take(take).ToArray(), users.Count() > take));
    }

    [HttpPost("Role/Create"), AdminJsonRequest]
    public async Task<ActionResult<TenantRoleItem>> CreateRole(IUnitOfWork unitOfWork, TenantRoleCreate request, CancellationToken cancellationToken)
    {
        var name = request.RoleName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100 || name.Any(char.IsControl))
            throw InvalidRequest();

        var connection = await AuthorizeAsync(unitOfWork, cancellationToken, mutation: true);
        var roleId = Guid.NewGuid();
        try
        {
            await SqlMapper.ExecuteAsync(connection, """
                INSERT dbo.TenantRoles (TenantId, RoleId, RoleName, NormalizedRoleName)
                VALUES (@tenantId, @roleId, @name, @normalized);
                """, new { tenantId = tenant.TenantId, roleId, name, normalized = name.ToUpperInvariant() }, cancellationToken: cancellationToken);
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            throw new ValidationError("DuplicateRoleName", null, "A role with this name already exists.");
        }
        await RecordMutationAsync(connection, "Role.Create", null, roleId, cancellationToken);
        return ConfirmCommit(unitOfWork, new TenantRoleItem(roleId, name));
    }

    [HttpPost("Role/SetPermissions"), AdminJsonRequest(association: true)]
    public async Task<ActionResult<ServiceResponse>> SetRolePermissions(IUnitOfWork unitOfWork, TenantRolePermissionsSet request, CancellationToken cancellationToken)
    {
        var keys = request.PermissionKeys ?? throw InvalidRequest();
        if (keys.Length > 4 || keys.Any(key => !TenantPermissions.IsDelegable(key)) || keys.Distinct(StringComparer.Ordinal).Count() != keys.Length)
            throw InvalidRequest();

        var connection = await AuthorizeAsync(unitOfWork, cancellationToken, mutation: true);
        await EnsureRoleAsync(connection, request.RoleId, cancellationToken);
        var tenantId = tenant.TenantId;
        var roleId = request.RoleId;
        await SqlMapper.ExecuteAsync(connection, "DELETE dbo.TenantRolePermissions WHERE TenantId = @tenantId AND RoleId = @roleId;",
            new { tenantId, roleId }, cancellationToken: cancellationToken);
        foreach (var key in keys.Order(StringComparer.Ordinal))
            await SqlMapper.ExecuteAsync(connection, "INSERT dbo.TenantRolePermissions (TenantId, RoleId, PermissionKey) VALUES (@tenantId, @roleId, @key);",
                new { tenantId, roleId, key }, cancellationToken: cancellationToken);
        await RecordMutationAsync(connection, "Role.SetPermissions", null, roleId, cancellationToken);
        return ConfirmCommit(unitOfWork, new ServiceResponse());
    }

    [HttpPost("Membership/SetRoles"), AdminJsonRequest(association: true)]
    public async Task<ActionResult<ServiceResponse>> SetMemberRoles(IUnitOfWork unitOfWork, TenantMemberRolesSet request, CancellationToken cancellationToken)
    {
        var roles = request.RoleIds ?? throw InvalidRequest();
        if (roles.Length > 128 || roles.Contains(Guid.Empty) || roles.Distinct().Count() != roles.Length)
            throw InvalidRequest();

        var connection = await AuthorizeAsync(unitOfWork, cancellationToken, mutation: true);
        await EnsureMemberAsync(connection, request.UserId, activeRequired: true, cancellationToken);
        var tenantId = tenant.TenantId;
        var userId = request.UserId;
        foreach (var roleId in roles.Order())
            await EnsureRoleAsync(connection, roleId, cancellationToken);
        await SqlMapper.ExecuteAsync(connection, "DELETE dbo.TenantUserRoles WHERE TenantId = @tenantId AND UserId = @userId;",
            new { tenantId, userId }, cancellationToken: cancellationToken);
        foreach (var roleId in roles.Order())
            await SqlMapper.ExecuteAsync(connection, "INSERT dbo.TenantUserRoles (TenantId, UserId, RoleId) VALUES (@tenantId, @userId, @roleId);",
                new { tenantId, userId, roleId }, cancellationToken: cancellationToken);
        await RecordMutationAsync(connection, "Membership.SetRoles", userId, null, cancellationToken);
        return ConfirmCommit(unitOfWork, new ServiceResponse());
    }

    [HttpPost("Membership/SetPermissions"), AdminJsonRequest(association: true)]
    public async Task<ActionResult<ServiceResponse>> SetMemberPermissions(IUnitOfWork unitOfWork, TenantMemberPermissionsSet request, CancellationToken cancellationToken)
    {
        var permissions = request.Permissions ?? throw InvalidRequest();
        if (permissions.Length > 4 || permissions.Any(permission => permission?.Granted is null || !TenantPermissions.IsDelegable(permission.PermissionKey)) ||
            permissions.Select(permission => permission.PermissionKey).Distinct(StringComparer.Ordinal).Count() != permissions.Length)
            throw InvalidRequest();

        var connection = await AuthorizeAsync(unitOfWork, cancellationToken, mutation: true);
        await EnsureMemberAsync(connection, request.UserId, activeRequired: true, cancellationToken);
        var tenantId = tenant.TenantId;
        var userId = request.UserId;
        await SqlMapper.ExecuteAsync(connection, "DELETE dbo.TenantUserPermissions WHERE TenantId = @tenantId AND UserId = @userId AND PermissionKey <> @admin;",
            new { tenantId, userId, admin = TenantPermissions.Admin }, cancellationToken: cancellationToken);
        foreach (var permission in permissions.OrderBy(permission => permission.PermissionKey, StringComparer.Ordinal))
            await SqlMapper.ExecuteAsync(connection, """
                INSERT dbo.TenantUserPermissions (TenantId, UserId, PermissionKey, Granted) VALUES (@tenantId, @userId, @key, @granted);
                """, new { tenantId, userId, key = permission.PermissionKey, granted = permission.Granted }, cancellationToken: cancellationToken);
        await RecordMutationAsync(connection, "Membership.SetPermissions", userId, null, cancellationToken);
        return ConfirmCommit(unitOfWork, new ServiceResponse());
    }

    [HttpPost("Membership/SetActive"), AdminJsonRequest]
    public async Task<ActionResult<ServiceResponse>> SetMemberActive(IUnitOfWork unitOfWork, TenantMemberActiveSet request, CancellationToken cancellationToken)
    {
        var active = request.IsActive ?? throw InvalidRequest();
        var connection = await AuthorizeAsync(unitOfWork, cancellationToken, mutation: true);
        await EnsureMemberAsync(connection, request.UserId, activeRequired: false, cancellationToken);
        var tenantId = tenant.TenantId;
        var userId = request.UserId;
        if ((await SqlMapper.QueryAsync<int>(connection, """
            SELECT 1 FROM dbo.TenantUserPermissions WITH (HOLDLOCK)
            WHERE TenantId = @tenantId AND UserId = @userId AND PermissionKey = @admin AND Granted = 1;
            """, new { tenantId, userId, admin = TenantPermissions.Admin }, cancellationToken: cancellationToken)).Any())
            throw new ValidationError("ProtectedAccount", null, "Tenant administrator membership requires an operator.");

        await SqlMapper.ExecuteAsync(connection, "UPDATE dbo.TenantMemberships SET IsActive = @active WHERE TenantId = @tenantId AND UserId = @userId;",
            new { tenantId, userId, active }, cancellationToken: cancellationToken);
        await RecordMutationAsync(connection, "Membership.SetActive", userId, null, cancellationToken);
        return ConfirmCommit(unitOfWork, new ServiceResponse());
    }

    private async Task<IDbConnection> AuthorizeAsync(IUnitOfWork unitOfWork, CancellationToken cancellationToken, bool mutation = false)
    {
        if (tenant is not TenantContext validated)
            throw new ValidationError("NotLoggedIn", null, "A valid bearer token is required.");

        var connection = unitOfWork.Connection;
        connection.SetCommandTimeout(5);
        await ApiTransactionGuard.EnsureAsync(unitOfWork, User, clock, cancellationToken, validated, lockTenantForAdministration: mutation);
        await TenantPermissions.RequireAsync(connection, tenant, TenantPermissions.Admin, cancellationToken);
        return connection;
    }

    private Task EnsureRoleAsync(IDbConnection connection, Guid roleId, CancellationToken cancellationToken) =>
        EnsureTargetAsync(connection, "SELECT 1 FROM dbo.TenantRoles WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND RoleId = @roleId;",
            new { tenantId = tenant.TenantId, roleId }, cancellationToken);

    private Task EnsureMemberAsync(IDbConnection connection, int userId, bool activeRequired, CancellationToken cancellationToken) =>
        EnsureTargetAsync(connection, """
            SELECT 1 FROM dbo.TenantMemberships WITH (UPDLOCK, HOLDLOCK)
            WHERE TenantId = @tenantId AND UserId = @userId AND (@activeRequired = 0 OR IsActive = 1);
            """, new { tenantId = tenant.TenantId, userId, activeRequired }, cancellationToken);

    private static async Task EnsureTargetAsync(IDbConnection connection, string sql, object parameters, CancellationToken cancellationToken)
    {
        if (!(await SqlMapper.QueryAsync<int>(connection, sql, parameters, cancellationToken: cancellationToken)).Any())
            throw new ValidationError("EntityNotFound", null, "The requested resource was not found.");
    }

    private Task RecordMutationAsync(IDbConnection connection, string operation, int? userId, Guid? roleId, CancellationToken cancellationToken) =>
        SqlMapper.ExecuteAsync(connection, """
            UPDATE dbo.Tenants SET PermissionRevision = PermissionRevision + 1 WHERE TenantId = @tenantId;
            INSERT dbo.TenantAdministrationAudit (TenantId, ActorUserId, TargetUserId, TargetRoleId, Operation)
            VALUES (@tenantId, @actorId, @userId, @roleId, @operation);
            """, new { tenantId = tenant.TenantId, actorId = tenant.UserId, userId, roleId, operation }, cancellationToken: cancellationToken);

    private static (int Skip, int Take) Page(TenantAdminPage request)
    {
        if (request.Skip < 0 || request.Take is < 1 or > 200)
            throw InvalidRequest();

        return (request.Skip, request.Take ?? 50);
    }

    private static ValidationError InvalidRequest() => new("InvalidRequest", null, "The request is not valid for this operation.");
}

public sealed record TenantAdminPage(int Skip, int? Take);
public sealed record TenantRoleItem(Guid RoleId, string RoleName);
public sealed record TenantRolePage(TenantRoleItem[] Entities, bool More);
public sealed record TenantMemberItem(int UserId, string DisplayName, bool IsActive);
public sealed record TenantMemberPage(TenantMemberItem[] Entities, bool More);
public sealed record TenantRoleCreate(string? RoleName);
public sealed record TenantRolePermissionsSet(Guid RoleId, string[]? PermissionKeys);
public sealed record TenantMemberRolesSet(int UserId, Guid[]? RoleIds);
public sealed record TenantMemberPermissionsSet(int UserId, TenantPermissionAssignment[]? Permissions);
public sealed record TenantPermissionAssignment(string? PermissionKey, bool? Granted);
public sealed record TenantMemberActiveSet(int UserId, bool? IsActive);
