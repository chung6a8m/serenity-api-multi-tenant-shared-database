using Microsoft.AspNetCore.Identity;

namespace SerenityApi.AppServices;

public sealed class UserPasswordValidator(UserCredentials credentials) : IUserPasswordValidator
{
    public PasswordValidationResult Validate(ref string? username, string? password) =>
        Validate(ref username, password, out _);

    public PasswordValidationResult Validate(ref string? username, string? password, out UserDefinition? verifiedUser)
    {
        verifiedUser = null;
        if (string.IsNullOrWhiteSpace(username))
            return PasswordValidationResult.EmptyUsername;

        if (string.IsNullOrEmpty(password))
            return PasswordValidationResult.EmptyPassword;

        username = username.Trim();
        var normalizedUsername = BaseUserRetrieveService.NormalizeUsername(username);
        var user = credentials.FindByUsername(normalizedUsername);
        if (!credentials.CheckAttempt(user?.UserId, normalizedUsername))
            return PasswordValidationResult.Throttle;

        var verification = UserCredentials.VerifyPassword(user, password);
        if (verification == PasswordVerificationResult.Failed || user is null)
            return PasswordValidationResult.Invalid;

        var isCurrent = verification == PasswordVerificationResult.SuccessRehashNeeded
            ? credentials.TryRehashPassword(user, password)
            : credentials.IsCurrent(user);
        if (!isCurrent)
            return PasswordValidationResult.Invalid;

        credentials.ResetAttempts(user.UserId!.Value);
        username = user.Username;
        verifiedUser = UserRetrieveService.CreateDefinition(user);
        return PasswordValidationResult.Valid;
    }
}
