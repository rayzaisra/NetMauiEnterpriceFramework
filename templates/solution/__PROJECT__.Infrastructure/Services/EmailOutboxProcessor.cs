using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Configuration;

using __PROJECT__.Application.Common;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Infrastructure.Services;

public class EmailOutboxProcessor
{
    private const int BatchSize = 20;
    private static readonly TimeSpan ClaimLockDuration = TimeSpan.FromMinutes(5);
    private static readonly HttpClient HttpClient = new();
    private static readonly Regex SecretValueRegex = new(
        @"(?i)\b(password|passwd|pwd|token|refresh_token|access_token|secret|client_secret|authorization|api[_-]?key)\b\s*[:=]\s*[^\s,;]+",
        RegexOptions.Compiled);
    private static readonly Regex BearerTokenRegex = new(
        @"(?i)\bBearer\s+[A-Za-z0-9._\-]+",
        RegexOptions.Compiled);
    private static readonly Regex JwtRegex = new(
        @"\beyJ[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\b",
        RegexOptions.Compiled);

    private readonly IUnitOfWork _unitOfWork;
    private readonly IErrorLogService _errorLog;
    private readonly IConfiguration _configuration;
    private readonly ISecurityPolicyProvider _securityPolicyProvider;

    public EmailOutboxProcessor(
        IUnitOfWork unitOfWork,
        IErrorLogService errorLog,
        IConfiguration configuration,
        ISecurityPolicyProvider securityPolicyProvider)
    {
        _unitOfWork = unitOfWork;
        _errorLog = errorLog;
        _configuration = configuration;
        _securityPolicyProvider = securityPolicyProvider;
    }

    public async Task ProcessPendingAsync()
    {
        await _unitOfWork.EmailOutbox.ScrubFinalizedBodiesAsync();

        var policy = await _securityPolicyProvider.GetAsync();
        var maxAttempts = Math.Clamp(policy.EmailRetryMaxAttempts, 1, 20);
        var claimId = $"outbox-{Guid.NewGuid():N}";
        var messages = await _unitOfWork.EmailOutbox.ClaimPendingAsync(
            claimId,
            DateTime.UtcNow,
            BatchSize,
            ClaimLockDuration,
            maxAttempts);

        if (messages.Count == 0)
        {
            return;
        }

        var providers = await _unitOfWork.EmailProviders.GetActiveProvidersAsync();

        foreach (var message in messages)
        {
            var provider = providers.FirstOrDefault(p =>
                                string.Equals(p.provider_type, message.provider_type, StringComparison.OrdinalIgnoreCase))
                            ?? providers.FirstOrDefault();

            if (provider == null)
            {
                SetFinalFallback(message, "No active email provider.");
                await _unitOfWork.EmailOutbox.UpdateAsync(message);
                await _unitOfWork.SaveChangesAsync();
                continue;
            }

            try
            {
                if (string.Equals(provider.provider_type, "SMTP", StringComparison.OrdinalIgnoreCase))
                {
                    await SendSmtpAsync(provider, message, GetPassPhrase());
                }
                else if (string.Equals(provider.provider_type, "GMAIL", StringComparison.OrdinalIgnoreCase))
                {
                    await SendGmailAsync(provider, message, GetPassPhrase());
                }
                else
                {
                    throw new InvalidOperationException("Unsupported email provider.");
                }

                message.status = "Sent";
                message.sent_at = DateTime.UtcNow;
                message.last_error = null;
                message.next_attempt_at = null;
                message.body_html = null;
                message.body_text = null;
                ClearClaim(message);
                await _unitOfWork.EmailOutbox.UpdateAsync(message);
                await _unitOfWork.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                var safeError = SanitizeError(ex);
                message.attempt_count++;
                if (message.attempt_count >= maxAttempts)
                {
                    SetFinalFallback(message, safeError);
                }
                else
                {
                    message.status = "Failed";
                    message.next_attempt_at = DateTime.UtcNow.AddMinutes(
                        Math.Min(60, Math.Pow(5, message.attempt_count)));
                    message.last_error = safeError;
                    ClearClaim(message);
                }

                await _unitOfWork.EmailOutbox.UpdateAsync(message);
                await _unitOfWork.SaveChangesAsync();
                await _errorLog.LogAsync(
                    "EmailOutbox",
                    "ERROR",
                    new InvalidOperationException(safeError));
            }
        }
    }

    private static void SetFinalFallback(tb_email_outbox message, string error)
    {
        message.status = "AdminFallback";
        message.next_attempt_at = null;
        message.last_error = error.Length > 2000 ? error[..2000] : error;
        message.body_html = null;
        message.body_text = null;
        ClearClaim(message);
    }

    private static void ClearClaim(tb_email_outbox message)
    {
        message.claimed_by = null;
        message.claimed_at = null;
        message.locked_until = null;
    }

    private static string SanitizeError(Exception exception)
    {
        var message = exception.GetBaseException().Message;
        if (string.IsNullOrWhiteSpace(message))
        {
            message = exception.Message;
        }

        var redacted = JwtRegex.Replace(message, "[REDACTED_JWT]");
        redacted = BearerTokenRegex.Replace(redacted, "Bearer [REDACTED]");
        redacted = SecretValueRegex.Replace(redacted, "$1=[REDACTED]");
        return redacted.Length > 2000 ? redacted[..2000] : redacted;
    }

    internal static async Task SendSmtpAsync(rf_email_provider provider, tb_email_outbox message, string? passPhrase = null)
    {
        using var config = JsonDocument.Parse(provider.configuration_json ?? "{}");
        var root = config.RootElement;
        var host = GetString(root, "host");
        var port = GetInt(root, "port", 587);
        if (!OutboundUrlGuard.TryValidateSmtpHost(host, port, out _))
        {
            throw new InvalidOperationException("SMTP host or port is not allowed.");
        }
        var username = GetString(root, "username");
        var rawPassword = GetString(root, "password");
        var password = SecretProtector.Unprotect(rawPassword, passPhrase);
        if (!string.IsNullOrWhiteSpace(rawPassword) && password == null)
        {
            throw new InvalidOperationException("Stored SMTP password could not be decrypted.");
        }

        var fromEmail = provider.from_email ?? GetString(root, "fromEmail");
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(fromEmail))
        {
            throw new InvalidOperationException("SMTP host/from email is not configured.");
        }

        using var client = new SmtpClient(host, port)
        {
            EnableSsl = GetBool(root, "enableSsl", true),
            Credentials = string.IsNullOrWhiteSpace(username)
                ? CredentialCache.DefaultNetworkCredentials
                : new NetworkCredential(username, password),
        };

        using var mail = new MailMessage
        {
            From = new MailAddress(fromEmail, provider.from_name ?? "Enterprise Portal"),
            Subject = message.subject,
            Body = message.body_html ?? message.body_text ?? string.Empty,
            IsBodyHtml = !string.IsNullOrWhiteSpace(message.body_html),
        };
        mail.To.Add(message.recipient);
        await client.SendMailAsync(mail);
    }

    internal static async Task SendGmailAsync(rf_email_provider provider, tb_email_outbox message, string? passPhrase = null)
    {
        using var config = JsonDocument.Parse(provider.configuration_json ?? "{}");
        var root = config.RootElement;
        var clientId = GetString(root, "clientId");
        var rawClientSecret = GetString(root, "clientSecret");
        var rawRefreshToken = GetString(root, "refreshToken");
        var clientSecret = SecretProtector.Unprotect(rawClientSecret, passPhrase);
        var refreshToken = SecretProtector.Unprotect(rawRefreshToken, passPhrase);
        if ((!string.IsNullOrWhiteSpace(rawClientSecret) && clientSecret == null)
            || (!string.IsNullOrWhiteSpace(rawRefreshToken) && refreshToken == null))
        {
            throw new InvalidOperationException("Stored Gmail OAuth secret could not be decrypted.");
        }

        var fromEmail = provider.from_email ?? GetString(root, "fromEmail");
        if (string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(clientSecret)
            || string.IsNullOrWhiteSpace(refreshToken)
            || string.IsNullOrWhiteSpace(fromEmail))
        {
            throw new InvalidOperationException("Gmail OAuth configuration is incomplete.");
        }

        using var tokenResponse = await HttpClient.PostAsync(
            "https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["refresh_token"] = refreshToken,
                ["grant_type"] = "refresh_token",
            }));
        var tokenBody = await tokenResponse.Content.ReadAsStringAsync();
        if (!tokenResponse.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Gmail token request failed: {tokenBody}");
        }

        using var tokenJson = JsonDocument.Parse(tokenBody);
        var accessToken = GetString(tokenJson.RootElement, "access_token");
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new InvalidOperationException("Gmail access token is empty.");
        }

        var rawMessage = $"From: {fromEmail}\r\n"
                         + $"To: {message.recipient}\r\n"
                         + $"Subject: {message.subject}\r\n"
                         + "MIME-Version: 1.0\r\n"
                         + "Content-Type: text/html; charset=UTF-8\r\n\r\n"
                         + (message.body_html ?? message.body_text ?? string.Empty);
        var raw = Convert.ToBase64String(Encoding.UTF8.GetBytes(rawMessage))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "https://gmail.googleapis.com/gmail/v1/users/me/messages/send");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
        request.Content = JsonContent.Create(new { raw });
        using var response = await HttpClient.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Gmail send failed: {await response.Content.ReadAsStringAsync()}");
        }
    }

    private string? GetPassPhrase() => _configuration["Encryption:PassPhrase"];

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static int GetInt(JsonElement element, string name, int fallback)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number)
            ? number
            : fallback;
    }

    private static bool GetBool(JsonElement element, string name, bool fallback)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return fallback;
        }

        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetBoolean();
        }

        return value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var result)
            ? result
            : fallback;
    }
}
