using System.Globalization;

using Microsoft.Extensions.Configuration;

using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.Interfaces;

namespace __PROJECT__.Infrastructure.Services;

public class SecurityPolicyProvider : ISecurityPolicyProvider
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IConfiguration _configuration;

    public SecurityPolicyProvider(IUnitOfWork unitOfWork, IConfiguration configuration)
    {
        _unitOfWork = unitOfWork;
        _configuration = configuration;
    }

    public async Task<SecurityPolicySettings> GetAsync(CancellationToken cancellationToken = default)
    {
        return new SecurityPolicySettings
        {
            PasswordExpiryDays = await ReadIntAsync(
                "PWDEXDAY",
                GetConfigInt("AppSettings:PasswordExpiryDays", 30),
                0,
                3650,
                cancellationToken),
            PasswordWarningDays = await ReadIntAsync(
                "PWDWARNDAY",
                GetConfigInt("AppSettings:PasswordWarningDays", 7),
                0,
                3650,
                cancellationToken),
            PasswordHistoryCount = await ReadIntAsync("PWDHISTCNT", 5, 0, 100, cancellationToken),
            ResetTokenExpiryMinutes = await ReadIntAsync("TRESETMIN", 60, 1, 1440, cancellationToken),
            ActivationTokenExpiryDays = await ReadIntAsync("TACTVDAY", 7, 1, 365, cancellationToken),
            EmailRetryMaxAttempts = await ReadIntAsync("TRETRYMAX", 3, 1, 20, cancellationToken),
            AdminLinkExpiryMinutes = await ReadIntAsync("TSHOWMIN", 30, 1, 1440, cancellationToken),
            LockoutMinutes = await ReadIntAsync("LOCKOUTMIN", 15, 1, 1440, cancellationToken),
            LoginTwoFactorEnabled = await ReadBoolAsync("LOGIN2FA", false, cancellationToken),
            ForceTwoFactorForAdmin = await ReadBoolAsync("ADM2FA", false, cancellationToken),
        };
    }

    private async Task<int> ReadIntAsync(
        string code,
        int fallback,
        int min,
        int max,
        CancellationToken cancellationToken)
    {
        var row = await _unitOfWork.DefaultValues.GetByCodeAsync(code, cancellationToken);
        var value = fallback;
        if (row != null
            && row.isActive != false
            && !string.IsNullOrWhiteSpace(row.def_value)
            && int.TryParse(row.def_value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
        }

        return Math.Clamp(value, min, max);
    }

    private async Task<bool> ReadBoolAsync(
        string code,
        bool fallback,
        CancellationToken cancellationToken)
    {
        var row = await _unitOfWork.DefaultValues.GetByCodeAsync(code, cancellationToken);
        if (row == null || row.isActive == false || string.IsNullOrWhiteSpace(row.def_value))
        {
            return fallback;
        }

        var value = row.def_value.Trim();
        if (value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (value == "0" || string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return fallback;
    }

    private int GetConfigInt(string key, int fallback)
        => int.TryParse(_configuration[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
}
