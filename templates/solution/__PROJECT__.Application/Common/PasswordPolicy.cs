namespace __PROJECT__.Application.Common;

public static class PasswordPolicy
{
    public static string? Validate(string? password, string? username = null)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 12)
        {
            return "Password must be at least 12 characters.";
        }

        if (!password.Any(char.IsUpper))
        {
            return "Password must contain an uppercase letter.";
        }

        if (!password.Any(char.IsLower))
        {
            return "Password must contain a lowercase letter.";
        }

        if (!password.Any(char.IsDigit))
        {
            return "Password must contain a number.";
        }

        if (password.All(char.IsLetterOrDigit))
        {
            return "Password must contain a special character.";
        }

        if (!string.IsNullOrWhiteSpace(username)
            && string.Equals(password, username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return "Password must not be the same as the username.";
        }

        return null;
    }
}
