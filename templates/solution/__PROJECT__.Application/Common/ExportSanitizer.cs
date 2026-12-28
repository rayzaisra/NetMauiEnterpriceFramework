using System.Globalization;

namespace __PROJECT__.Application.Common;

public static class ExportSanitizer
{
    public static string SanitizeFormula(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var trimmed = value.TrimStart(' ', '\t', '\r', '\n');
        if (trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@')
        {
            return "'" + value;
        }

        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n')
        {
            return "'" + value;
        }

        return value;
    }

    public static string SanitizeExcelValue(object? value) => value switch
    {
        null => string.Empty,
        bool boolean => boolean ? "Yes" : "No",
        string stringValue => SanitizeFormula(stringValue),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
        _ => SanitizeFormula(value.ToString()),
    };

    public static string SanitizeTextValue(object? value)
    {
        var text = value switch
        {
            null => string.Empty,
            bool boolean => boolean ? "Yes" : "No",
            string stringValue => stringValue,
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty,
            _ => value.ToString() ?? string.Empty,
        };

        return SanitizeFormula(text
            .Replace("|", "/", StringComparison.Ordinal)
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\t", " ", StringComparison.Ordinal));
    }

    public static bool IsSensitiveColumn(string? column)
    {
        if (string.IsNullOrWhiteSpace(column))
        {
            return false;
        }

        var normalized = column.Trim().ToLowerInvariant();
        return normalized == "configuration_json"
               || normalized.Contains("password", StringComparison.Ordinal)
               || normalized.Contains("passwd", StringComparison.Ordinal)
               || normalized.Contains("secret", StringComparison.Ordinal)
               || normalized.Contains("token", StringComparison.Ordinal)
               || normalized.Contains("connectionstring", StringComparison.Ordinal)
               || normalized.Contains("connection_string", StringComparison.Ordinal)
               || normalized.Contains("api_key", StringComparison.Ordinal)
               || normalized.Contains("apikey", StringComparison.Ordinal);
    }
}
