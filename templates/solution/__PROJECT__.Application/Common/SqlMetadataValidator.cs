using System.Text;
using System.Text.RegularExpressions;

namespace __PROJECT__.Application.Common;

public static class SqlMetadataValidator
{
    public enum SqlMetadataKind
    {
        ReadOnly,
        Mutation,
    }

    private static readonly Regex IdentifierRegex = new(
        @"^[A-Za-z_][A-Za-z0-9_]*$",
        RegexOptions.Compiled);

    private static readonly Regex DangerousKeywordRegex = new(
        @"\b(xp_[a-z0-9_]+|sp_[a-z0-9_]+|openrowset|openquery|opendatasource|opendata|bulk|dbcc|backup|restore|shutdown|reconfigure|kill|waitfor|create|alter|drop|truncate|grant|revoke|deny)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ReadOnlyForbiddenRegex = new(
        @"\b(insert|update|delete|merge|into)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex MutationForbiddenRegex = new(
        @"\b(select)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex LeadingVerbRegex = new(
        @"^(?:\(|\s)*(select|with|exec|execute|insert|update|delete|merge)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ApprovedExecRegex = new(
        @"^\s*\(?\s*exec(?:ute)?\s+(?:\[?dbo\]?\s*\.\s*)?\[?usp_[a-z0-9_]+\]?(?:\s|$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex MutationVerbRegex = new(
        @"\b(insert|update|delete|merge)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string? Validate(string? sql, SqlMetadataKind kind, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(sql))
        {
            return null;
        }

        if (sql.Length > 100_000)
        {
            return $"{fieldName} is too long.";
        }

        var cleaned = StripLiteralsAndComments(sql, out var hasComment);
        if (hasComment)
        {
            return $"{fieldName} must not contain SQL comments.";
        }

        var trimmed = cleaned.Trim();
        while (trimmed.EndsWith(';'))
        {
            trimmed = trimmed[..^1].TrimEnd();
        }

        if (trimmed.Contains(';'))
        {
            return $"{fieldName} must contain a single SQL statement.";
        }

        var dangerous = DangerousKeywordRegex.Match(trimmed);
        if (dangerous.Success)
        {
            return $"{fieldName} contains a disallowed SQL keyword ('{dangerous.Value}').";
        }

        var leading = LeadingVerbRegex.Match(trimmed);
        if (!leading.Success)
        {
            return $"{fieldName} must start with an allowed SQL statement.";
        }

        var verb = leading.Groups[1].Value.ToLowerInvariant();
        if (kind == SqlMetadataKind.ReadOnly)
        {
            if (verb is "insert" or "update" or "delete" or "merge")
            {
                return $"{fieldName} must be a read-only SELECT or approved EXEC usp_ statement.";
            }

            var forbidden = ReadOnlyForbiddenRegex.Match(trimmed);
            if (forbidden.Success)
            {
                return $"{fieldName} contains a disallowed SQL keyword ('{forbidden.Value}').";
            }

            if (verb is "exec" or "execute" && !ApprovedExecRegex.IsMatch(trimmed))
            {
                return $"{fieldName} may only execute approved usp_ procedures.";
            }
        }
        else
        {
            if (verb == "select")
            {
                return $"{fieldName} must be a mutation statement (INSERT, UPDATE, DELETE, MERGE) or approved EXEC usp_.";
            }

            if (verb == "with" && !MutationVerbRegex.IsMatch(trimmed))
            {
                return $"{fieldName} must contain a mutation statement.";
            }

            if (verb is "exec" or "execute" && !ApprovedExecRegex.IsMatch(trimmed))
            {
                return $"{fieldName} may only execute approved usp_ procedures.";
            }

            if (verb is "insert" or "update" or "delete" or "merge")
            {
                var mutation = MutationVerbRegex.Match(trimmed);
                if (!mutation.Success)
                {
                    return $"{fieldName} must contain a mutation statement.";
                }
            }
        }

        return null;
    }

    public static string? ValidateIdentifier(string? identifier, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(identifier))
        {
            return null;
        }

        var trimmed = identifier.Trim();
        if (trimmed.Length > 128 || !IdentifierRegex.IsMatch(trimmed))
        {
            return $"{fieldName} must be a valid SQL identifier.";
        }

        return null;
    }

    private static string StripLiteralsAndComments(string sql, out bool hasComment)
    {
        hasComment = false;
        var builder = new StringBuilder(sql.Length);
        var inSingle = false;
        var inDouble = false;
        var inBracket = false;

        for (var index = 0; index < sql.Length; index++)
        {
            var ch = sql[index];
            var next = index + 1 < sql.Length ? sql[index + 1] : '\0';

            if (inSingle)
            {
                if (ch == '\'')
                {
                    if (next == '\'')
                    {
                        index++;
                        builder.Append(' ');
                    }
                    else
                    {
                        inSingle = false;
                    }
                }

                builder.Append(' ');
                continue;
            }

            if (inDouble)
            {
                if (ch == '"')
                {
                    if (next == '"')
                    {
                        index++;
                        builder.Append(' ');
                    }
                    else
                    {
                        inDouble = false;
                    }
                }

                builder.Append(' ');
                continue;
            }

            if (inBracket)
            {
                if (ch == ']')
                {
                    if (next == ']')
                    {
                        index++;
                        builder.Append(' ');
                    }
                    else
                    {
                        inBracket = false;
                        builder.Append(' ');
                    }
                }
                else
                {
                    builder.Append(ch);
                }

                continue;
            }

            if (ch == '-' && next == '-')
            {
                hasComment = true;
                break;
            }

            if (ch == '/' && next == '*')
            {
                hasComment = true;
                break;
            }

            if (ch == '\'')
            {
                inSingle = true;
                builder.Append(' ');
                continue;
            }

            if (ch == '"')
            {
                inDouble = true;
                builder.Append(' ');
                continue;
            }

            if (ch == '[')
            {
                inBracket = true;
                builder.Append(' ');
                continue;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }
}
