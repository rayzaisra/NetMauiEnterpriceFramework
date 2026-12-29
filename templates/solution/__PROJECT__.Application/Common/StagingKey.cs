using System.Security.Cryptography;
using System.Text;

namespace __PROJECT__.Application.Common;

public static class StagingKey
{
    public static string ComputeHash(string tableName, string key)
    {
        var payload = Encoding.UTF8.GetBytes($"{tableName}\u001f{key}");
        return Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
    }

    public static string? Truncate(string? value, int maxLength = 450)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
