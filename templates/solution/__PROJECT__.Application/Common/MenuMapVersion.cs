using System.Security.Cryptography;
using System.Text;

namespace __PROJECT__.Application.Common;

public static class MenuMapVersion
{
    public static string Compute(string groupId, IEnumerable<long>? menuIds)
    {
        var normalizedGroup = (groupId ?? string.Empty).Trim();
        var ids = (menuIds ?? Enumerable.Empty<long>()).Distinct().OrderBy(id => id);
        var payload = $"{normalizedGroup}|{string.Join(",", ids)}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }
}
