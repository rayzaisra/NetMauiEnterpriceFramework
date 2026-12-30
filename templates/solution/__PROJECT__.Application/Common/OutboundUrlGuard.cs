using System.Net;
using System.Net.Sockets;

namespace __PROJECT__.Application.Common;

public static class OutboundUrlGuard
{
    private static readonly HashSet<int> DefaultAllowedSmtpPorts = new() { 25, 465, 587, 2525 };

    public static bool TryValidateHttpUrl(string? value, out Uri? uri, out string error)
    {
        uri = null;
        error = "A valid HTTP/HTTPS URL is required.";
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var parsed) || parsed == null)
        {
            return false;
        }

        if (!string.Equals(parsed.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            error = "Only HTTP/HTTPS URLs are allowed.";
            return false;
        }

        if (!string.IsNullOrEmpty(parsed.UserInfo))
        {
            error = "URL credentials are not allowed.";
            return false;
        }

        if (!TryValidateHost(parsed.Host, out error))
        {
            return false;
        }

        uri = parsed;
        error = string.Empty;
        return true;
    }

    public static bool TryValidateSmtpHost(string? host, int port, out string error)
    {
        if (!DefaultAllowedSmtpPorts.Contains(port))
        {
            error = "SMTP port is not allowed.";
            return false;
        }

        return TryValidateHost(host, out error);
    }

    public static bool TryValidateHost(string? host, out string error)
    {
        error = "A valid host is required.";
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var normalized = host.Trim().TrimEnd('.');
        if (normalized.Length == 0 || normalized.Contains('/') || normalized.Contains('\\') || normalized.Contains(' '))
        {
            return false;
        }

        if (string.Equals(normalized, "localhost", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
        {
            error = "Host is not allowed.";
            return false;
        }

        if (IPAddress.TryParse(normalized, out var literalIp))
        {
            if (IsBlockedIp(literalIp))
            {
                error = "Host is not allowed.";
                return false;
            }

            error = string.Empty;
            return true;
        }

        try
        {
            var addresses = Dns.GetHostAddresses(normalized);
            if (addresses.Length == 0)
            {
                error = "Host could not be resolved.";
                return false;
            }

            if (addresses.Any(IsBlockedIp))
            {
                error = "Host is not allowed.";
                return false;
            }
        }
        catch
        {
            error = "Host could not be resolved.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    private static bool IsBlockedIp(IPAddress ipAddress)
    {
        if (IPAddress.IsLoopback(ipAddress))
        {
            return true;
        }

        if (ipAddress.IsIPv4MappedToIPv6)
        {
            ipAddress = ipAddress.MapToIPv4();
        }

        var bytes = ipAddress.GetAddressBytes();
        if (ipAddress.AddressFamily == AddressFamily.InterNetwork && bytes.Length == 4)
        {
            var a = bytes[0];
            var b = bytes[1];
            if (a == 0 || a == 10 || a == 127) return true;
            if (a == 100 && b >= 64 && b <= 127) return true; // carrier-grade NAT
            if (a == 169 && b == 254) return true; // link-local / metadata
            if (a == 172 && b >= 16 && b <= 31) return true;
            if (a == 192 && b == 168) return true;
            if (a == 192 && b == 0 && bytes[2] == 2) return true; // TEST-NET-1
            if (a == 198 && (b == 18 || b == 19)) return true; // benchmarking
            if (a == 198 && b == 51 && bytes[2] == 100) return true; // TEST-NET-2
            if (a == 203 && b == 0 && bytes[2] == 113) return true; // TEST-NET-3
            if (a >= 224) return true; // multicast/reserved
            return false;
        }

        if (ipAddress.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ipAddress.IsIPv6LinkLocal || ipAddress.IsIPv6SiteLocal || ipAddress.IsIPv6Multicast) return true;
            if (ipAddress.Equals(IPAddress.IPv6None) || ipAddress.Equals(IPAddress.IPv6Loopback)) return true;
            // fc00::/7 unique local
            if ((bytes[0] & 0xfe) == 0xfc) return true;
            // fe80::/10 link local
            if (bytes[0] == 0xfe && (bytes[1] & 0xc0) == 0x80) return true;
            // 2001:db8::/32 documentation
            if (bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8) return true;
        }

        return false;
    }
}
