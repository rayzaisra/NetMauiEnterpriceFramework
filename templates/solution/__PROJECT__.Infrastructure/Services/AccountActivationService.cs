using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Configuration;

using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Domain.Enums;

namespace __PROJECT__.Infrastructure.Services;

public class AccountActivationService : IAccountActivationService
{
    private const string ActivationPurpose = "ACTIVATE";

    private readonly IUnitOfWork _unitOfWork;
    private readonly IPasswordHasherService _passwordHasher;
    private readonly ISecurityPolicyProvider _securityPolicyProvider;
    private readonly IConfiguration _configuration;

    public AccountActivationService(
        IUnitOfWork unitOfWork,
        IPasswordHasherService passwordHasher,
        ISecurityPolicyProvider securityPolicyProvider,
        IConfiguration configuration)
    {
        _unitOfWork = unitOfWork;
        _passwordHasher = passwordHasher;
        _securityPolicyProvider = securityPolicyProvider;
        _configuration = configuration;
    }

    public async Task RequestActivationAsync(
        um_user_app user,
        string? publicBaseUrl = null,
        CancellationToken cancellationToken = default)
    {
        var settings = await _securityPolicyProvider.GetAsync(cancellationToken);
        var now = DateTime.Now;
        var oldTokens = await _unitOfWork.PasswordResetTokens.GetUnusedByUserAsync(
            user.user_id,
            ActivationPurpose,
            cancellationToken);
        foreach (var oldToken in oldTokens)
        {
            oldToken.used_at = now;
        }

        var rawToken = GenerateToken();
        var expiresAt = DateTime.UtcNow.AddDays(settings.ActivationTokenExpiryDays);
        await _unitOfWork.PasswordResetTokens.AddAsync(new tb_password_reset_token
        {
            id = Guid.NewGuid(),
            user_id = user.user_id,
            token_hash = HashToken(rawToken),
            purpose = ActivationPurpose,
            expires_at = expiresAt,
            created_date = now,
        }, cancellationToken);

        var link = BuildActivationLink(rawToken, publicBaseUrl);
        var template = await _unitOfWork.EmailTemplates.GetActiveByKeyAsync("ACTIVATE_ACCOUNT", cancellationToken);
        var subject = template?.subject ?? "Activate your account";
        var body = template?.body_html
                   ?? "<p>Hello {{full_name}},</p><p>Activate your account by opening the link below.</p><p><a href=\"{{link}}\">Activate Account</a></p><p>This link expires in {{expiry_days}} days.</p>";
        body = body
            .Replace("{{full_name}}", user.full_name ?? user.user_id, StringComparison.OrdinalIgnoreCase)
            .Replace("{{user_id}}", user.user_id, StringComparison.OrdinalIgnoreCase)
            .Replace("{{link}}", link, StringComparison.OrdinalIgnoreCase)
            .Replace("{{expiry_days}}", settings.ActivationTokenExpiryDays.ToString(), StringComparison.OrdinalIgnoreCase);
        var text = $"Activate your account by opening this link:\n\n{link}\n\nThis link expires in {settings.ActivationTokenExpiryDays} days. If you did not expect this, ignore this message.";

        var provider = await _unitOfWork.EmailProviders.GetActiveProviderAsync(cancellationToken);
        var canEmail = provider != null && !string.IsNullOrWhiteSpace(user.email);
        await _unitOfWork.EmailOutbox.AddAsync(new tb_email_outbox
        {
            id = Guid.NewGuid(),
            provider_type = canEmail ? provider!.provider_type : null,
            recipient = user.email ?? string.Empty,
            subject = subject,
            // AdminFallback must never retain activation link/token in the outbox.
            body_html = canEmail ? body : null,
            body_text = canEmail ? text : null,
            reference_type = "ACCOUNT_ACTIVATION",
            reference_id = user.user_id,
            status = canEmail ? "Pending" : "AdminFallback",
            next_attempt_at = canEmail ? DateTime.UtcNow : null,
            created_date = now,
        }, cancellationToken);
    }

    public async Task<bool> ValidateTokenAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        return await _unitOfWork.PasswordResetTokens.AnyValidByHashAsync(
            HashToken(token),
            ActivationPurpose,
            cancellationToken);
    }

    public async Task<BaseGeneralResponse> ActivateAsync(
        string token,
        string newPassword,
        string confirmNewPassword,
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(newPassword, confirmNewPassword, StringComparison.Ordinal))
        {
            return Fail("New password and confirmation do not match.");
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return Fail("Activation token is invalid or has expired.");
        }

        await using var transaction = await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var activationToken = await _unitOfWork.PasswordResetTokens.TryConsumeAsync(
                HashToken(token),
                ActivationPurpose,
                DateTime.UtcNow,
                cancellationToken);
            if (activationToken == null)
            {
                return Fail("Activation token is invalid or has expired.");
            }

            var user = await _unitOfWork.UmUserApp.GetByIdAsync(activationToken.user_id);
            if (user == null || user.isActive != true || user.isDeleted == true)
            {
                return Fail("User is not available.");
            }

            if (!string.IsNullOrWhiteSpace(user.password))
            {
                return Fail("Account is already activated.");
            }

            var policyError = PasswordPolicy.Validate(newPassword, user.user_id);
            if (policyError != null)
            {
                return Fail(policyError);
            }

            var now = DateTime.Now;
            user.password = _passwordHasher.HashPassword(newPassword);
            user.last_password_change_date = now;
            user.modifiedDate = now;

            var flag = await _unitOfWork.UmUserAppFlag.GetByUserIdAsync(user.user_id);
            if (flag == null)
            {
                flag = new um_user_app_flag
                {
                    user_id = user.user_id,
                    is_first_login = false,
                    last_password_changed_date = now,
                    failed_password_attempt_count = 0,
                };
                await _unitOfWork.UmUserAppFlag.AddAsync(flag);
            }
            else
            {
                flag.is_first_login = false;
                flag.is_locked = false;
                flag.is_login = false;
                flag.session_id = null;
                flag.last_password_changed_date = now;
                flag.failed_password_attempt_count = 0;
                flag.failed_password_attempt_date = null;
                flag.lockout_until = null;
                flag.lockout_level = 0;
                flag.last_locked_out_date = null;
                await _unitOfWork.UmUserAppFlag.UpdateAsync(flag);
            }

            await _unitOfWork.RefreshTokens.RevokeAllUserTokensAsync(user.user_id);
            await _unitOfWork.UmUserAppSession.RemoveAsync(user.user_id);
            await _unitOfWork.BrowserSessions.DeactivateByUserIdAsync(user.user_id, now, cancellationToken);
            await _unitOfWork.PasswordResetTokens.InvalidateAllForUserAsync(user.user_id, null, DateTime.UtcNow, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Success("Account activated successfully. Please sign in with your new password.");
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private string BuildActivationLink(string token, string? publicBaseUrl)
    {
        var baseUrl = !string.IsNullOrWhiteSpace(publicBaseUrl)
            ? publicBaseUrl.TrimEnd('/')
            : (_configuration["PasswordReset:PublicBaseUrl"] ?? "https://localhost:44353").TrimEnd('/');
        return $"{baseUrl}/activate-account?token={Uri.EscapeDataString(token)}";
    }

    private static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static string HashToken(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private static BaseGeneralResponse Success(string message) => new()
    {
        Success = true,
        Code = Const.SUCCESS_CODE,
        Message = message,
    };

    private static BaseGeneralResponse Fail(string message) => new()
    {
        Success = false,
        Code = Const.ERROR_CODE,
        Message = message,
    };
}
