using Microsoft.Data.SqlClient;
using Serenity.Extensions;
using SerenityApi.AppServices;
using System.Data;
using System.Net.Mail;
using System.Security.Claims;

namespace SerenityApi.Administration;

public sealed class AdministrationUserWriter
{
    private readonly AdministrationWriteGuard guard;
    private readonly UserCredentials credentials;
    private readonly IOptions<PermissionServiceOptions> rootOptions;

    internal AdministrationUserWriter(AdministrationWriteGuard guard, UserCredentials credentials,
        IOptions<PermissionServiceOptions> rootOptions)
    {
        this.guard = guard;
        this.credentials = credentials;
        this.rootOptions = rootOptions;
    }

    internal async Task<AdminUserVersionResponse> CreateAsync(IUnitOfWork unit, ClaimsPrincipal caller,
        AdminUserCreateRequest request, string correlation, CancellationToken cancellationToken)
    {
        var actor = await guard.EnsureAsync(unit, caller, credentials: true, cancellationToken);
        var username = Username(request.Username);
        EnsureNotReserved(username);
        var displayName = DisplayName(request.DisplayName);
        var email = Email(request.Email);
        if (request.InitialPassword is null)
            throw AdminRequestLimits.InvalidRequest();

        int id;
        try
        {
            id = credentials.CreateLocalAccount(unit, username, displayName, email, request.InitialPassword, actor.Id);
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            throw DuplicateUsername();
        }
        await Audit(unit, actor, id, "UserCreate", correlation, ["Username", "DisplayName", "Email", "InitialPassword"], cancellationToken);
        return await ReadVersionAsync(unit.Connection, id, cancellationToken);
    }

    internal async Task<AdminUserVersionResponse> UpdateAsync(IUnitOfWork unit, ClaimsPrincipal caller,
        AdminUserUpdateRequest request, string correlation, CancellationToken cancellationToken)
    {
        var actor = await guard.EnsureAsync(unit, caller, credentials: false, cancellationToken);
        var target = await LockUserAsync(unit.Connection, request.UserId, request.Version, cancellationToken);
        ValidateTarget(actor, target);
        var patch = request.Entity ?? throw AdminRequestLimits.InvalidRequest();
        var username = patch.HasUsername ? Username(patch.Username) : target.Username!;
        var displayName = patch.HasDisplayName ? DisplayName(patch.DisplayName) : target.DisplayName!;
        var email = patch.HasEmail ? Email(patch.Email) : target.Email;
        var active = patch.HasIsActive ? patch.IsActive ?? throw AdminRequestLimits.InvalidRequest() : target.IsActive == 1;
        var changed = new List<string>();
        if (username != target.Username)
        {
            EnsureNotReserved(target.Username!);
            EnsureNotReserved(username);
            changed.Add("Username");
        }
        if (email != target.Email)
            changed.Add("Email");
        if (changed.Count != 0)
            actor.RequireCredentials();

        if (displayName != target.DisplayName)
            changed.Add("DisplayName");
        if (active != (target.IsActive == 1))
        {
            if (!active)
                await EnsureMayRemoveActiveUserAsync(unit.Connection, actor, target, cancellationToken);
            changed.Add("IsActive");
        }
        if (changed.Count == 0)
            return new(request.UserId, request.Version);

        try
        {
            var affected = await SqlMapper.ExecuteAsync(unit.Connection, """
                UPDATE dbo.Users SET Username = @username, NormalizedUsername = @normalizedUsername,
                    DisplayName = @displayName, Email = @email, NormalizedEmail = @normalizedEmail,
                    IsActive = @active, UpdateDate = SYSUTCDATETIME(), UpdateUserId = @actorId
                WHERE UserId = @id AND Version = @version;
                """, new
            {
                username, normalizedUsername = username.ToUpperInvariant(), displayName, email,
                normalizedEmail = email?.ToUpperInvariant(), active, actorId = actor.Id, id = request.UserId, version = request.Version
            }, cancellationToken: cancellationToken);
            if (affected != 1)
                throw VersionConflict();
        }
        catch (SqlException exception) when (exception.Number is 2601 or 2627)
        {
            throw DuplicateUsername();
        }
        credentials.InvalidateOnCommit(unit, target);
        if (username != target.Username)
            credentials.InvalidateOnCommit(unit, new UserRow { UserId = target.UserId, Username = username });
        await Audit(unit, actor, request.UserId, "UserUpdate", correlation, changed, cancellationToken);
        return await ReadVersionAsync(unit.Connection, request.UserId, cancellationToken);
    }

    internal async Task<AdminUserVersionResponse> SetPasswordAsync(IUnitOfWork unit, ClaimsPrincipal caller,
        AdminUserSetPasswordRequest request, string correlation, CancellationToken cancellationToken)
    {
        var actor = await guard.EnsureAsync(unit, caller, credentials: true, cancellationToken);
        var target = await LockUserAsync(unit.Connection, request.UserId, request.Version, cancellationToken);
        EnsureNotSelf(actor, target);
        ValidateTarget(actor, target);
        if (request.NewPassword is null || !UserCredentials.IsLocalSource(target.Source))
            throw AdminRequestLimits.InvalidRequest();
        if (!credentials.SetPassword(unit, target, request.NewPassword))
            throw VersionConflict();
        await Audit(unit, actor, request.UserId, "UserSetPassword", correlation, ["NewPassword"], cancellationToken);
        return await ReadVersionAsync(unit.Connection, request.UserId, cancellationToken);
    }

    internal async Task<ServiceResponse> DeleteAsync(IUnitOfWork unit, ClaimsPrincipal caller,
        AdminUserDeleteRequest request, string correlation, CancellationToken cancellationToken)
    {
        var actor = await guard.EnsureAsync(unit, caller, credentials: false, cancellationToken);
        var target = await LockUserAsync(unit.Connection, request.UserId, request.Version, cancellationToken);
        ValidateTarget(actor, target);
        await EnsureMayRemoveActiveUserAsync(unit.Connection, actor, target, cancellationToken);
        try
        {
            await SqlMapper.ExecuteAsync(unit.Connection, """
                DELETE FROM dbo.UserPermissions WHERE UserId = @id;
                DELETE FROM dbo.UserRoles WHERE UserId = @id;
                DELETE FROM dbo.Users WHERE UserId = @id;
                """, new { id = request.UserId }, cancellationToken: cancellationToken);
        }
        catch (SqlException exception) when (exception.Number == 547)
        {
            throw new ValidationError("UserInUse", null, "The user is referenced by other records.");
        }
        credentials.InvalidateOnCommit(unit, target);
        await Audit(unit, actor, request.UserId, "UserDelete", correlation, [], cancellationToken);
        return new ServiceResponse();
    }

    internal static async Task<UserRow> LockUserAsync(IDbConnection connection, int id, Guid version,
        CancellationToken cancellationToken)
    {
        AdminRequestLimits.RequirePositive(id);
        if (version == Guid.Empty)
            throw AdminRequestLimits.InvalidRequest();
        var candidates = await SqlMapper.QueryAsync<UserRow>(connection, """
            SELECT UserId, Username, DisplayName, Email, Source, PasswordHash, PasswordSalt,
                IsActive, Version, SecurityRevision
            FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE UserId = @id;
            """, new { id }, cancellationToken: cancellationToken);
        var target = candidates.SingleOrDefault() ?? throw AdminRequestLimits.MissingEntity();
        if (target.Version != version)
            throw VersionConflict();
        return target;
    }

    internal void ValidateTarget(AdministrationWriteGuard.Actor actor, UserRow target)
    {
        if (rootOptions.Value.IsSuperAdmin(target.Username) && !actor.Grants.IsSuperAdmin)
            throw ProtectedAccount();
        actor.Grants.ValidateUser(new UserDefinition
        {
            UserId = target.UserId!.Value,
            Username = target.Username!,
            IsActive = target.IsActive!.Value
        });
    }

    internal static async Task<AdminUserVersionResponse> ReadVersionAsync(IDbConnection connection, int id,
        CancellationToken cancellationToken) => new(id, (await SqlMapper.QueryAsync<Guid>(connection,
            "SELECT Version FROM dbo.Users WHERE UserId = @id", new { id }, cancellationToken: cancellationToken)).Single());

    private async Task EnsureMayRemoveActiveUserAsync(IDbConnection connection, AdministrationWriteGuard.Actor actor,
        UserRow target, CancellationToken cancellationToken)
    {
        EnsureNotSelf(actor, target);
        if (!rootOptions.Value.IsSuperAdmin(target.Username))
            return;
        var names = SettingsList.Split(rootOptions.Value.SuperAdmins ?? PermissionServiceOptions.DefaultSuperAdmins)
            .Select(name => name.ToUpperInvariant()).ToArray();
        var otherRoots = await SqlMapper.QueryAsync<UserRow>(connection, """
            SELECT Username, IsActive, Source, PasswordHash, PasswordSalt
            FROM dbo.Users WITH (UPDLOCK, HOLDLOCK)
            WHERE NormalizedUsername IN @names AND UserId <> @id AND IsActive = 1;
            """, new { names, id = target.UserId }, cancellationToken: cancellationToken);
        if (!otherRoots.Any(root => rootOptions.Value.IsSuperAdmin(root.Username) && UserCredentials.HasUsableCredential(root)))
            throw new ValidationError("LastActiveSuperAdmin", null, "At least one usable active super administrator is required.");
    }

    private static void EnsureNotSelf(AdministrationWriteGuard.Actor actor, UserRow target)
    {
        if (actor.Id == target.UserId)
            throw new ValidationError("SelfMutationDenied", null, "This operation cannot target the caller.");
    }

    private void EnsureNotReserved(string username)
    {
        if (rootOptions.Value.IsSuperAdmin(username))
            throw ProtectedAccount();
    }

    private static string Username(string? value)
    {
        var name = value?.Trim();
        return name is { Length: <= 100 } && UserHelper.IsValidUsername(name) ? name : throw AdminRequestLimits.InvalidRequest();
    }

    private static string DisplayName(string? value) => value?.Trim() is { Length: > 0 and <= 100 } name
        ? name : throw AdminRequestLimits.InvalidRequest();

    private static string? Email(string? value)
    {
        if (value is null)
            return null;
        var email = value.Trim();
        return email.Length <= 100 && MailAddress.TryCreate(email, out var parsed) && parsed.Address == email
            ? email : throw AdminRequestLimits.InvalidRequest();
    }

    private static Task Audit(IUnitOfWork unit, AdministrationWriteGuard.Actor actor, int targetId,
        string operation, string correlation, IEnumerable<string> fields, CancellationToken cancellationToken) =>
        AdministrationAudit.RecordAsync(unit.Connection, actor.Id, targetId, operation, correlation, fields, cancellationToken);

    private static ValidationError ProtectedAccount() =>
        new("ProtectedAccount", null, "The configured super administrator account is protected.");

    private static ValidationError DuplicateUsername() =>
        new("DuplicateUsername", null, "This username is already in use.");

    private static ValidationError VersionConflict() =>
        new("AdministrationVersionConflict", null, "The record changed. Reload it before submitting another command.");
}
