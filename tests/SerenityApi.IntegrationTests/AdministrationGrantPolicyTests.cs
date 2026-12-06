using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Serenity.Extensions;
using System.Security.Claims;
using Xunit;
using static SerenityApi.IntegrationTests.AuthenticationProofTests;

namespace SerenityApi.IntegrationTests;

[Collection("Serenity host")]
public sealed class AdministrationGrantPolicyTests(AuthenticationFixture fixture) : IClassFixture<AuthenticationFixture>
{
    [Fact]
    public async Task DelegatedActorCannotChangeInactiveTargetWithRetainedPrivilegedAssignment()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var actor = await CreateUser(fixture, "delegated", allowRead: false);
        var target = await CreateUser(fixture, "privileged-target", allowRead: false);
        await using var sql = new SqlConnection(fixture.ConnectionString);
        await sql.OpenAsync(cancellationToken);
        using var seed = sql.CreateCommand();
        seed.CommandText = """
            INSERT dbo.UserPermissions (UserId, PermissionKey, Granted)
            VALUES (@actorId, 'Administration:Security', 1), (@targetId, 'Administration:Credentials', 1);
            UPDATE dbo.Users SET IsActive = 0 WHERE UserId = @targetId;
            """;
        seed.Parameters.AddWithValue("@actorId", actor.Id);
        seed.Parameters.AddWithValue("@targetId", target.Id);
        await seed.ExecuteNonQueryAsync(cancellationToken);

        await using var scope = fixture.Host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var accessor = services.GetRequiredService<IHttpContextAccessor>();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, actor.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)), new Claim(ClaimTypes.Name, actor.Username)], "Synthetic"));
        accessor.HttpContext = new DefaultHttpContext { RequestServices = services, User = principal };
        try
        {
            var provider = services.GetRequiredService<IUserGrantedPermissionsProvider>();
            Assert.Contains("Administration:Credentials", provider.GetGrantedPermissions(target.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            var validator = services.GetRequiredService<IPermissionGrantValidator>();
            Assert.False(validator.IsSuperAdmin);
            Assert.NotNull(validator.GetUserDenial(new UserDefinition
            {
                UserId = target.Id, Username = target.Username, IsActive = 0
            }));
            Assert.Same(principal, accessor.HttpContext.User);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }
}
