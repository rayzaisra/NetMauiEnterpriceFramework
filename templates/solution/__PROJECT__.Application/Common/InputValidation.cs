using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace __PROJECT__.Application.Common;

public static class InputValidation
{
    private static readonly Regex IdentifierRegex = new(@"^[A-Za-z0-9._-]+$", RegexOptions.Compiled);
    private static readonly EmailAddressAttribute EmailValidator = new();

    public static bool IsValidIdentifier(string? value, int maxLength = 100)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLength && IdentifierRegex.IsMatch(trimmed);
    }

    public static bool IsValidEmail(string? value)
        => string.IsNullOrWhiteSpace(value)
           || (value.Trim().Length <= 254 && EmailValidator.IsValid(value.Trim()));

    public static bool IsReasonableText(string? value, int maxLength)
    {
        if (value == null)
        {
            return true;
        }

        if (value.Length > maxLength)
        {
            return false;
        }

        return !value.Any(ch => char.IsControl(ch) && ch != '\r' && ch != '\n' && ch != '\t');
    }

    public static string? ValidateDictionary<T>(
        IEnumerable<KeyValuePair<string, T>>? values,
        int maxCount = 200,
        int maxKeyLength = 100,
        int maxValueLength = 10000)
    {
        if (values == null)
        {
            return "Values are required.";
        }

        var items = values.ToList();
        if (items.Count > maxCount)
        {
            return $"No more than {maxCount} values are allowed.";
        }

        foreach (var pair in items)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Key.Length > maxKeyLength)
            {
                return "A value key is invalid or too long.";
            }

            if (pair.Value is string text && text.Length > maxValueLength)
            {
                return "A value is too long.";
            }
        }

        return null;
    }
}
