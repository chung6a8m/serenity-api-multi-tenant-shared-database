using SerenityApi.Sdk;
using Xunit;

namespace SerenityApi.SdkTests;

public sealed class AdministrationCredentialTests
{
    [Fact]
    public void PasswordDtoDiagnosticsAreRedacted()
    {
        const string secret = "synthetic-diagnostics-marker";
        var create = new AdminUserCreateRequest
        {
            Username = "synthetic",
            DisplayName = "Synthetic",
            InitialPassword = secret
        };
        var set = new AdminUserSetPasswordRequest { UserId = 2, Version = Guid.NewGuid(), NewPassword = secret };
        Assert.DoesNotContain(secret, create.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(secret, set.ToString(), StringComparison.Ordinal);
    }
}
