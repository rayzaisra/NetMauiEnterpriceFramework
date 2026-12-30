namespace __PROJECT__.Shared.Utils;

public static class NotificationHrefValidator
{
    public static bool IsExportDownloadPath(string? href)
        => TryGetExportDownloadPath(href, null, out _);

    public static bool TryGetExportDownloadPath(string? href, string? appBaseUri, out string? path)
    {
        path = null;
        if (!TryGetSafePath(href, appBaseUri, out var safePath) || string.IsNullOrWhiteSpace(safePath))
        {
            return false;
        }

        var pathOnly = safePath.Split('?', '#')[0];
        if (!pathOnly.StartsWith("/api/export/download-export/", StringComparison.OrdinalIgnoreCase)
            && !pathOnly.StartsWith("/api/export/download/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        path = safePath;
        return true;
    }

    public static bool TryGetSafePath(string? href, string? appBaseUri, out string? path)
    {
        path = null;
        if (string.IsNullOrWhiteSpace(href))
        {
            return false;
        }

        var candidate = href.Trim();
        if (candidate.Any(char.IsControl) || candidate.Contains('\\'))
        {
            return false;
        }

        if (TryNormalizeRelativePath(candidate, out var relativePath))
        {
            path = relativePath;
            return true;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var absolute)
            || (absolute.Scheme != Uri.UriSchemeHttp && absolute.Scheme != Uri.UriSchemeHttps)
            || !Uri.TryCreate(appBaseUri, UriKind.Absolute, out var appBase))
        {
            return false;
        }

        var candidateOrigin = $"{absolute.Scheme}://{absolute.Authority}";
        var appOrigin = $"{appBase.Scheme}://{appBase.Authority}";
        if (!string.Equals(candidateOrigin, appOrigin, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var normalized = absolute.PathAndQuery + absolute.Fragment;
        if (!normalized.StartsWith('/'))
        {
            normalized = "/" + normalized;
        }

        if (!TryNormalizeRelativePath(normalized, out var normalizedPath))
        {
            return false;
        }

        path = normalizedPath;
        return true;
    }

    private static bool TryNormalizeRelativePath(string? href, out string path)
    {
        path = string.Empty;
        if (string.IsNullOrWhiteSpace(href))
        {
            return false;
        }

        var candidate = href.Trim();
        if (candidate.Any(char.IsControl)
            || candidate.Contains('\\')
            || candidate.StartsWith("//", StringComparison.Ordinal)
            || !candidate.StartsWith('/'))
        {
            return false;
        }

        var pathOnly = candidate.Split('?', '#')[0];
        string decodedPath;
        try
        {
            decodedPath = Uri.UnescapeDataString(pathOnly);
        }
        catch
        {
            return false;
        }

        if (decodedPath.Any(char.IsControl)
            || decodedPath.Contains('\\')
            || decodedPath.StartsWith("//", StringComparison.Ordinal)
            || decodedPath.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Any(segment => segment.Equals("..", StringComparison.Ordinal)))
        {
            return false;
        }

        path = candidate;
        return true;
    }
}
