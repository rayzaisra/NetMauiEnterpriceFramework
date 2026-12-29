using System.Security.Cryptography;
using System.Text;

namespace __PROJECT__.Application.Common;

public static class IdempotencyFingerprint
{
    public const int MaxKeyLength = 128;

    public static bool TryNormalizeKey(string? raw, out string? key, out string? error)
    {
        key = null;
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > MaxKeyLength)
        {
            error = $"Idempotency-Key must be {MaxKeyLength} characters or fewer.";
            return false;
        }

        if (trimmed.Any(char.IsControl))
        {
            error = "Idempotency-Key contains invalid characters.";
            return false;
        }

        key = trimmed;
        return true;
    }

    public static async Task<string> ComputeRequestHashAsync(
        string method,
        string path,
        string? queryString,
        Stream? body,
        CancellationToken cancellationToken = default)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var prefix = $"{method.ToUpperInvariant()}\n{path}\n{queryString ?? string.Empty}\n";
        hash.AppendData(Encoding.UTF8.GetBytes(prefix));

        if (body != null && body.CanRead)
        {
            if (body.CanSeek)
            {
                body.Position = 0;
            }

            var buffer = new byte[81920];
            int read;
            while ((read = await body.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
            {
                hash.AppendData(buffer, 0, read);
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
}
