using Serenity.Extensions;
using SerenityApi.Administration;
using System.Globalization;

namespace SerenityApi.AppServices;

internal sealed class UserGrantedPermissionsProvider(TargetPermissionEvaluator evaluator) : IUserGrantedPermissionsProvider
{
    public IEnumerable<string> GetGrantedPermissions(string userId) =>
        int.TryParse(userId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0
            ? evaluator.RetainedPermissions(id)
            : throw new InvalidOperationException("The target user has an invalid identifier.");
}
