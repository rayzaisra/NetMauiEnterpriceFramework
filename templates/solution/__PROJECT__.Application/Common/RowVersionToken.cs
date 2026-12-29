namespace __PROJECT__.Application.Common;

public static class RowVersionToken
{
    public static string? ToToken(byte[]? value)
        => value is { Length: > 0 } ? Convert.ToBase64String(value) : null;

    public static string? Normalize(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var value = token.Trim();
        if (value.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
        {
            value = value[2..].Trim();
        }

        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
        {
            value = value[1..^1];
        }

        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public static byte[]? Parse(string? token)
    {
        var value = Normalize(token);
        if (value == null || value == "*")
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(value);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static bool Matches(byte[]? current, string? token)
    {
        if (current == null || current.Length == 0)
        {
            return false;
        }

        var candidate = Parse(token);
        return candidate != null && candidate.AsSpan().SequenceEqual(current);
    }

    public static bool MatchesTokens(string? currentToken, string? providedToken)
    {
        var current = Parse(currentToken);
        var provided = Parse(providedToken);
        return current != null && provided != null && current.AsSpan().SequenceEqual(provided);
    }

    public static string? FormatETag(string? token)
    {
        var normalized = Normalize(token);
        return normalized == null ? null : $"\"{normalized}\"";
    }

    public static string? FromIfMatch(string? header)
        => Normalize(header);
}
