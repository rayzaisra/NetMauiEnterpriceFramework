using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Configuration;

using __PROJECT__.Application.Interfaces;

namespace __PROJECT__.Infrastructure.Services;

public class BrowserIdentityService : IBrowserIdentityService
{
    private readonly byte[] _key;

    public BrowserIdentityService(IConfiguration configuration)
    {
        var key = configuration["BrowserBinding:SigningKey"];
        if (string.IsNullOrWhiteSpace(key) || key.Trim().Length < 32)
        {
            throw new InvalidOperationException(
                "BrowserBinding:SigningKey is required and must be at least 32 characters long.");
        }

        _key = Encoding.UTF8.GetBytes(key.Trim());
    }

    public string CreateSignedBrowserId()
    {
        var browserId = Guid.NewGuid().ToString("N");
        return Sign(browserId);
    }

    public bool TryValidate(string? signedBrowserId, out string browserId)
    {
        browserId = string.Empty;
        if (string.IsNullOrWhiteSpace(signedBrowserId))
        {
            return false;
        }

        var parts = signedBrowserId.Split('.', 2, StringSplitOptions.None);
        if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
        {
            return false;
        }

        var candidateId = parts[0];
        if (!Guid.TryParseExact(candidateId, "N", out _))
        {
            return false;
        }

        var expectedSignature = ComputeSignature(candidateId);
        if (!FixedTimeEquals(expectedSignature, parts[1]))
        {
            return false;
        }

        browserId = candidateId;
        return true;
    }

    private string Sign(string browserId)
        => $"{browserId}.{ComputeSignature(browserId)}";

    private string ComputeSignature(string browserId)
    {
        var hash = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(browserId));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool FixedTimeEquals(string leftHex, string rightHex)
    {
        byte[] left;
        byte[] right;
        try
        {
            left = Convert.FromHexString(leftHex);
            right = Convert.FromHexString(rightHex);
        }
        catch (FormatException)
        {
            return false;
        }

        if (left.Length != right.Length)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(left, right);
    }
}
