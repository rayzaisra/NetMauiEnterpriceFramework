using System.Security.Claims;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Interfaces;

namespace __PROJECT__.Api.Controllers;

[ApiController]
[Route("api/client-error")]
[AllowAnonymous]
public partial class ClientErrorController : ControllerBase
{
    private const int MaxMessageLength = 3500;
    private const int MaxSourceLength = 100;
    private const int MaxPlatformLength = 50;

    private readonly IErrorLogService _errorLog;

    public ClientErrorController(IErrorLogService errorLog)
    {
        _errorLog = errorLog;
    }

    [HttpPost]
    [RequestSizeLimit(16_384)]
    public async Task<IActionResult> Log([FromBody] ClientErrorLogDto request)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
        {
            return BadRequest(new { message = "Message is required." });
        }

        var source = SanitizeText(request.Source, MaxSourceLength);
        if (string.IsNullOrWhiteSpace(source))
        {
            source = "Client";
        }

        var platform = SanitizeText(request.Platform, MaxPlatformLength);
        if (string.IsNullOrWhiteSpace(platform))
        {
            platform = "unknown";
        }

        var detail = RedactSecrets(SanitizeText(request.Message, MaxMessageLength));
        var stack = RedactSecrets(SanitizeText(request.StackTrace, MaxMessageLength));
        var actor = User.Identity?.IsAuthenticated == true
            ? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            : null;

        var exception = new Exception(
            $"{detail}{Environment.NewLine}Platform: {platform}{Environment.NewLine}{stack}");

        await _errorLog.LogAsync(source, "ERROR", exception, actor);
        return Ok(new { success = true });
    }

    private static string SanitizeText(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var cleaned = new string(value
            .Trim()
            .Where(ch => !char.IsControl(ch) || ch == '\r' || ch == '\n' || ch == '\t')
            .ToArray());

        return cleaned.Length > maxLength ? cleaned[..maxLength] : cleaned;
    }

    private static string RedactSecrets(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var redacted = JwtRegex().Replace(value, "[REDACTED_JWT]");
        redacted = BearerTokenRegex().Replace(redacted, "Bearer [REDACTED]");
        redacted = SecretValueRegex().Replace(redacted, "$1=[REDACTED]");
        return redacted;
    }

    [GeneratedRegex(
        @"(?i)\b(password|passwd|pwd|token|refresh_token|access_token|secret|client_secret|authorization|api[_-]?key)\b\s*[:=]\s*[^\s,;]+")]
    private static partial Regex SecretValueRegex();

    [GeneratedRegex(@"(?i)\bBearer\s+[A-Za-z0-9._\-]+")]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\b")]
    private static partial Regex JwtRegex();
}
