using System.Net;
using Microsoft.Data.SqlClient;
using Xunit;

namespace SerenityApi.IntegrationTests;

public sealed partial class AuthenticationProofTests
{
    [Theory]
    [InlineData("RolePermission")]
    [InlineData("UserRole")]
    [InlineData("UserPermission")]
    public async Task CommittedPermissionChangesTakeEffectWithTheSameBearer(string source)
    {
        var user = await CreateUser("permission", allowRead: false);
        await using var sql = await OpenSql();
        var roleId = await CreateWarehouseReaderRole(sql, grantRead: source != "RolePermission");

        var (grant, revoke) = source switch
        {
            "RolePermission" => (
                "INSERT dbo.RolePermissions (RoleId, PermissionKey) VALUES (@role, 'Warehouse:Read');",
                "DELETE dbo.RolePermissions WHERE RoleId = @role AND PermissionKey = 'Warehouse:Read';"),
            "UserRole" => (
                "INSERT dbo.UserRoles (UserId, RoleId) VALUES (@user, @role);",
                "DELETE dbo.UserRoles WHERE UserId = @user AND RoleId = @role;"),
            "UserPermission" => (
                "UPDATE dbo.UserPermissions SET Granted = 1 WHERE UserId = @user AND PermissionKey = 'Warehouse:Read';",
                "UPDATE dbo.UserPermissions SET Granted = 0 WHERE UserId = @user AND PermissionKey = 'Warehouse:Read';"),
            _ => throw new ArgumentOutOfRangeException(nameof(source))
        };

        if (source != "UserRole")
            await ChangePermission(sql, "INSERT dbo.UserRoles (UserId, RoleId) VALUES (@user, @role);", user.Id, roleId);
        if (source == "UserPermission")
            await ChangePermission(sql,
                "INSERT dbo.UserPermissions (UserId, PermissionKey, Granted) VALUES (@user, 'Warehouse:Read', 0);",
                user.Id, roleId);

        using var browser = fixture.CreateClient();
        using var api = fixture.CreateClient();
        var authorization = AuthorizationRequest.Create();
        var code = await GrantCode(browser, user, authorization);
        using var exchange = await ExchangeCode(api, code, authorization.Verifier);
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        var accessToken = await ReadAccessToken(exchange);

        // Warm both the initial denial and the subsequent grant on the same host.
        await AssertPermissionDenied();
        var generation = await ReadPermissionGeneration(sql);
        await MutateAndAdvanceGeneration(grant);
        using (var granted = await List(api, accessToken))
            await AssertWarehouseResult(granted, user);

        await using (var transaction = (SqlTransaction)await sql.BeginTransactionAsync(Cancellation))
        {
            await ChangePermission(sql, revoke, user.Id, roleId, transaction);
            Assert.Equal(generation + 1, await ReadPermissionGeneration(sql, transaction));
            await transaction.RollbackAsync(Cancellation);
        }
        Assert.Equal(generation, await ReadPermissionGeneration(sql));
        using (var stillGranted = await List(api, accessToken))
            await AssertWarehouseResult(stillGranted, user);

        await MutateAndAdvanceGeneration(revoke);
        await AssertPermissionDenied();
        await MutateAndAdvanceGeneration(grant);
        using var restored = await List(api, accessToken);
        await AssertWarehouseResult(restored, user);

        async Task MutateAndAdvanceGeneration(string statement)
        {
            await ChangePermission(sql, statement, user.Id, roleId);
            Assert.Equal(++generation, await ReadPermissionGeneration(sql));
        }

        async Task AssertPermissionDenied()
        {
            using var denied = await List(api, accessToken);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            using var body = await ReadJson(denied);
            Assert.Equal("AccessDenied", body.RootElement.GetProperty("Error").GetProperty("Code").GetString());
        }
    }

    private static async Task<int> CreateWarehouseReaderRole(SqlConnection sql, bool grantRead)
    {
        using var command = sql.CreateCommand();
        command.CommandText = """
            INSERT dbo.Roles (RoleName) VALUES (@name);
            DECLARE @id int = CONVERT(int, SCOPE_IDENTITY());
            IF @grant = 1
                INSERT dbo.RolePermissions (RoleId, PermissionKey) VALUES (@id, 'Warehouse:Read');
            SELECT @id;
            """;
        command.Parameters.AddWithValue("@name", $"warehouse-reader-{Guid.NewGuid():N}");
        command.Parameters.AddWithValue("@grant", grantRead);
        return Assert.IsType<int>(await command.ExecuteScalarAsync(Cancellation));
    }

    internal static async Task ChangePermission(SqlConnection sql, string statement, int userId, int roleId,
        SqlTransaction? transaction = null)
    {
        using var command = sql.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = statement;
        command.Parameters.AddWithValue("@user", userId);
        command.Parameters.AddWithValue("@role", roleId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Cancellation));
    }

    private static async Task<long> ReadPermissionGeneration(SqlConnection sql, SqlTransaction? transaction = null)
    {
        using var command = sql.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT Generation FROM dbo.PermissionGeneration WHERE Id = 1;";
        return Assert.IsType<long>(await command.ExecuteScalarAsync(Cancellation));
    }
}
