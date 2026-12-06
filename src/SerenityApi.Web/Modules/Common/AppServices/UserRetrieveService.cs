using MyRow = SerenityApi.Administration.UserRow;

namespace SerenityApi.AppServices;

public class UserRetrieveService(ITwoLevelCache cache, ISqlConnections sqlConnections)
    : BaseUserRetrieveService<MyRow>(cache, sqlConnections)
{
    protected override UserDefinition ToUserDefinition(MyRow user) => CreateDefinition(user, includePasswordHash: true);

    internal static UserDefinition CreateDefinition(MyRow user, bool includePasswordHash = false)
    {
        return new UserDefinition
        {
            UserId = user.UserId!.Value,
            SecurityRevision = user.SecurityRevision.GetValueOrDefault(),
            Username = user.Username!,
            Email = user.Email!,
            UserImage = user.UserImage,
            DisplayName = user.DisplayName!,
            IsActive = user.IsActive!.Value,
            Source = user.Source!,
            PasswordHash = includePasswordHash ? user.PasswordHash : null,
            PasswordSalt = user.PasswordSalt,
            UpdateDate = user.UpdateDate,
            LastDirectoryUpdate = user.LastDirectoryUpdate
        };
    }
}
