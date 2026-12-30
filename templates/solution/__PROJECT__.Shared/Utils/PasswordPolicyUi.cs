using __PROJECT__.Application.Common;
using __PROJECT__.Shared.Services;

namespace __PROJECT__.Shared.Utils;

public static class PasswordPolicyUi
{
    public static string? Validate(LanguageService language, string? password, string? username = null)
    {
        var error = PasswordPolicy.Validate(password, username);
        return error == null ? null : Localize(language, error);
    }

    public static string Localize(LanguageService language, string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return string.Empty;
        }

        return message switch
        {
            "Password must be at least 12 characters." => language["PasswordPolicyMinLength"],
            "Password must contain an uppercase letter." => language["PasswordPolicyUppercase"],
            "Password must contain a lowercase letter." => language["PasswordPolicyLowercase"],
            "Password must contain a number." => language["PasswordPolicyNumber"],
            "Password must contain a special character." => language["PasswordPolicySpecial"],
            "Password must not be the same as the username." => language["PasswordPolicySameAsUsername"],
            "Password has been used before. Please use a new password." => language["PasswordPolicyReuse"],
            "Current password is incorrect." => language["CurrentPasswordIncorrect"],
            "New password and confirmation do not match." => language["NewPasswordAndConfirmationDoNotMatch"],
            _ => message,
        };
    }
}
