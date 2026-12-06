using Serenity.Extensions;
using SerenityApi.AppServices;
using SerenityApi.Authentication;
using System.Data;
using System.Text;

namespace SerenityApi.Administration;

internal sealed class AdministrationBootstrap(ISqlConnections connections, IOptions<PermissionServiceOptions> permissions,
    UserCredentials credentials, IConfiguration configuration)
{
    internal static string[] ConfiguredNames(PermissionServiceOptions options)
    {
        var names = SettingsList.Split(options.SuperAdmins ?? "")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0 || names.Any(name => name.Length > 100 || !UserHelper.IsValidUsername(name)))
            throw new InvalidOperationException("Configure a nonempty list of valid SuperAdmins.");
        return names;
    }

    internal bool Apply(Func<string> readPassword)
    {
        var names = ConfiguredNames(permissions.Value);
        var username = configuration["Administration:BootstrapUsername"] ?? (names.Length == 1 ? names[0] : null);
        if (username is null || !names.Contains(username, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Configure Administration:BootstrapUsername as one of the SuperAdmins.");

        using var connection = connections.NewFor<UserRow>();
        using var unitOfWork = new UnitOfWork(connection);
        AdministrationWriteGuard.LockAdministration(unitOfWork);
        var normalized = username.ToUpperInvariant();
        var existing = SqlMapper.Query<UserRow>(connection, """
            SELECT UserId, Username, Source, PasswordHash, PasswordSalt, IsActive, SecurityRevision
            FROM dbo.Users WITH (UPDLOCK, HOLDLOCK) WHERE NormalizedUsername = @normalized;
            """, new { normalized }).SingleOrDefault();
        if (existing is not null && UserCredentials.HasUsableCredential(existing))
        {
            if (existing.IsActive != 1)
                throw new InvalidOperationException("An initialized inactive bootstrap account requires operator recovery.");
            return false;
        }

        if (existing is null)
            credentials.CreateLocalAccount(unitOfWork, username, username, null, readPassword(), actorId: 1);
        else if (existing.PasswordSalt != "unassigned" || !credentials.SetPassword(unitOfWork, existing, readPassword(), activate: true))
            throw new InvalidOperationException("The existing bootstrap account cannot be initialized.");

        unitOfWork.Commit();
        return true;
    }

    internal async Task<bool> IsReadyAsync(CancellationToken cancellationToken)
    {
        var names = ConfiguredNames(permissions.Value).Select(name => name.ToUpperInvariant()).ToArray();
        using var connection = connections.NewFor<UserRow>();
        var roots = await SecurityAuthorityUnavailableException.ReadAsync(() => SqlMapper.QueryAsync<UserRow>(connection,
            """
            SELECT Username, Source, PasswordHash, PasswordSalt, IsActive
            FROM dbo.Users
            WHERE NormalizedUsername IN @names AND IsActive = 1;
            """, new { names }, cancellationToken: cancellationToken));
        return roots.Any(root => permissions.Value.IsSuperAdmin(root.Username) && UserCredentials.HasUsableCredential(root));
    }

    internal static string ReadPassword()
    {
        if (Console.IsInputRedirected)
            return Console.ReadLine() ?? throw new InvalidOperationException("Bootstrap credential input is required.");

        Console.Error.Write("Root password: ");
        var value = new StringBuilder();
        try
        {
            while (true)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Enter)
                    return value.ToString();
                if (key.Key == ConsoleKey.Backspace && value.Length != 0)
                    value.Length--;
                else if (!char.IsControl(key.KeyChar))
                    value.Append(key.KeyChar);
            }
        }
        finally
        {
            Console.Error.WriteLine();
            value.Clear();
        }
    }
}
