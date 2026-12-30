using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Configuration;

using __PROJECT__.Application.DTOs.Auth;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Domain.Enums;

namespace __PROJECT__.Infrastructure.Services;

public class AdminOneTimeLinkService : IAdminOneTimeLinkService
{
    private const string ResetPurpose = "RESET";
    private const string ActivatePurpose = "ACTIVATE";

    private readonly IUnitOfWork _unitOfWork;
    private readonly ISecurityPolicyProvider _securityPolicyProvider;
    private readonly IConfiguration _configuration;
    private readonly INotificationService _notificationService;
    private readonly IErrorLogService _errorLog;

    public AdminOneTimeLinkService(
        IUnitOfWork unitOfWork,
        ISecurityPolicyProvider securityPolicyProvider,
        IConfiguration configuration,
        INotificationService notificationService,
        IErrorLogService errorLog)
    {
        _unitOfWork = unitOfWork;
        _securityPolicyProvider = securityPolicyProvider;
        _configuration = configuration;
        _notificationService = notificationService;
        _errorLog = errorLog;
    }

    public async Task<OneTimeLinkResponseDto> GenerateAsync(
        string actorUserId,
        string targetUserId,
        string purpose,
        string? actorIpAddress,
        string? publicBaseUrl,
        CancellationToken cancellationToken = default)
    {
        var normalizedPurpose = NormalizePurpose(purpose);
        var target = await _unitOfWork.UmUserApp.GetByIdAsync(targetUserId)
            ?? throw new KeyNotFoundException("User not found.");

        if (target.isDeleted == true || target.isActive != true)
        {
            throw new InvalidOperationException("User is not active.");
        }

        var settings = await _securityPolicyProvider.GetAsync(cancellationToken);
        var now = DateTime.Now;
        var nowUtc = DateTime.UtcNow;

        var oldTokens = await _unitOfWork.PasswordResetTokens.GetUnusedByUserAsync(target.user_id, normalizedPurpose, cancellationToken);
        foreach (var oldToken in oldTokens)
        {
            oldToken.used_at = now;
        }

        var rawToken = GenerateToken();
        var expiresAtUtc = nowUtc.AddMinutes(Math.Max(1, settings.AdminLinkExpiryMinutes));
        await _unitOfWork.PasswordResetTokens.AddAsync(new tb_password_reset_token
        {
            id = Guid.NewGuid(),
            user_id = target.user_id,
            token_hash = HashToken(rawToken),
            purpose = normalizedPurpose,
            expires_at = expiresAtUtc,
            created_by_ip = actorIpAddress,
            created_date = now,
        }, cancellationToken);

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var link = BuildLink(normalizedPurpose, rawToken, publicBaseUrl);

        // Audit without token/link.
        try
        {
            await _errorLog.LogAsync("OneTimeLink", "INFO", new InvalidOperationException(
                $"One-time {normalizedPurpose} link generated. actor={actorUserId}; target={target.user_id}; ip={actorIpAddress ?? "-"}; expiresUtc={expiresAtUtc:O}"));
        }
        catch { }

        await _notificationService.CreateAsync(
            target.user_id,
            normalizedPurpose == ActivatePurpose ? "Account activation link generated" : "Password reset link generated",
            normalizedPurpose == ActivatePurpose
                ? "An administrator generated an account activation link for your account. Contact your administrator if you did not expect this."
                : "An administrator generated a password reset link for your account. Contact your administrator if you did not expect this.",
            null,
            normalizedPurpose == ActivatePurpose ? NotificationTypeIds.PasswordReset : NotificationTypeIds.PasswordReset);

        return new OneTimeLinkResponseDto
        {
            Purpose = normalizedPurpose,
            Link = link,
            ExpiresAtUtc = expiresAtUtc,
        };
    }

    private static string NormalizePurpose(string? purpose)
    {
        var normalized = (purpose ?? string.Empty).Trim().ToUpperInvariant();
        return normalized switch
        {
            ResetPurpose => ResetPurpose,
            ActivatePurpose => ActivatePurpose,
            _ => throw new InvalidOperationException("Purpose must be RESET or ACTIVATE."),
        };
    }

    private string BuildLink(string purpose, string token, string? publicBaseUrl)
    {
        var baseUrl = !string.IsNullOrWhiteSpace(publicBaseUrl)
            ? publicBaseUrl.TrimEnd('/')
            : (_configuration["PasswordReset:PublicBaseUrl"] ?? "https://localhost:44353").TrimEnd('/');

        var path = purpose == ActivatePurpose ? "/activate-account" : "/reset-password";
        return $"{baseUrl}{path}?token={Uri.EscapeDataString(token)}";
    }

    private static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(48);
        return Convert.ToBase64String(bytes).Replace("+", "-").Replace("/", "_").TrimEnd('=');
    }

    private static string HashToken(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToBase64String(bytes);
    }
}

