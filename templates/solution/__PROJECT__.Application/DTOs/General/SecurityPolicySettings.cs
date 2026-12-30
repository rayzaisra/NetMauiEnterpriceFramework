namespace __PROJECT__.Application.DTOs.General;

public class SecurityPolicySettings
{
    public int PasswordExpiryDays { get; set; } = 30;
    public int PasswordWarningDays { get; set; } = 7;
    public int PasswordHistoryCount { get; set; } = 5;
    public int ResetTokenExpiryMinutes { get; set; } = 60;
    public int ActivationTokenExpiryDays { get; set; } = 7;
    public int EmailRetryMaxAttempts { get; set; } = 3;
    public int AdminLinkExpiryMinutes { get; set; } = 30;
    public int LockoutMinutes { get; set; } = 15;
    public bool LoginTwoFactorEnabled { get; set; }
    public bool ForceTwoFactorForAdmin { get; set; }
}
