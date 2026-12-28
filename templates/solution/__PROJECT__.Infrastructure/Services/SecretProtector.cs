using System.Security.Cryptography;
using System.Text;

namespace __PROJECT__.Infrastructure.Services;

internal static class SecretProtector
{
    private const string PrefixV1 = "enc:v1:";
    private const string PrefixV2 = "enc:v2:";
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public static string Protect(string value, string? passphrase)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (string.IsNullOrWhiteSpace(passphrase))
        {
            throw new InvalidOperationException(
                "Encryption:PassPhrase is required to protect secret values.");
        }

        var key = SHA256.HashData(Encoding.UTF8.GetBytes(passphrase));
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var plain = Encoding.UTF8.GetBytes(value);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];

        using (var aesGcm = new AesGcm(key, TagSize))
        {
            aesGcm.Encrypt(nonce, plain, cipher, tag);
        }

        var payload = new byte[NonceSize + TagSize + cipher.Length];
        Buffer.BlockCopy(nonce, 0, payload, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, payload, NonceSize, TagSize);
        Buffer.BlockCopy(cipher, 0, payload, NonceSize + TagSize, cipher.Length);
        return PrefixV2 + Convert.ToBase64String(payload);
    }

    public static string? Unprotect(string? value, string? passphrase)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        if (value.StartsWith(PrefixV2, StringComparison.Ordinal))
        {
            return UnprotectV2(value, passphrase);
        }

        if (value.StartsWith(PrefixV1, StringComparison.Ordinal))
        {
            return UnprotectV1(value, passphrase);
        }

        return value;
    }

    public static string Reencrypt(string value, string? passphrase)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var plain = Unprotect(value, passphrase);
        if (plain == null)
        {
            throw new InvalidOperationException(
                "Stored secret value could not be decrypted. Re-enter the secret value.");
        }

        return Protect(plain, passphrase);
    }

    private static string? UnprotectV2(string value, string? passphrase)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
        {
            return null;
        }

        try
        {
            var payload = Convert.FromBase64String(value[PrefixV2.Length..]);
            if (payload.Length < NonceSize + TagSize)
            {
                return null;
            }

            var nonce = payload.AsSpan(0, NonceSize);
            var tag = payload.AsSpan(NonceSize, TagSize);
            var cipher = payload.AsSpan(NonceSize + TagSize);
            var plain = new byte[cipher.Length];
            var key = SHA256.HashData(Encoding.UTF8.GetBytes(passphrase));

            using var aesGcm = new AesGcm(key, TagSize);
            aesGcm.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return null;
        }
    }

    private static string? UnprotectV1(string value, string? passphrase)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
        {
            return null;
        }

        try
        {
            var payload = Convert.FromBase64String(value[PrefixV1.Length..]);
            using var aes = Aes.Create();
            aes.Key = SHA256.HashData(Encoding.UTF8.GetBytes(passphrase));
            var ivLength = aes.BlockSize / 8;
            if (payload.Length <= ivLength)
            {
                return null;
            }

            var iv = payload[..ivLength];
            var cipher = payload[ivLength..];
            aes.IV = iv;

            using var decryptor = aes.CreateDecryptor();
            var plain = decryptor.TransformFinalBlock(cipher, 0, cipher.Length);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return null;
        }
    }
}
