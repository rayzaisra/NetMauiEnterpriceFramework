using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Application.DTOs.Auth;

public class VerifyTwoFactorRequestDto
{
    [Required]
    [StringLength(200)]
    public string TwoFactorToken { get; set; } = string.Empty;

    [Required]
    [StringLength(6, MinimumLength = 6)]
    [RegularExpression("^[0-9]{6}$", ErrorMessage = "Verification code must be 6 digits.")]
    public string Otp { get; set; } = string.Empty;

    public bool RememberMe { get; set; }
}

public class ResendTwoFactorRequestDto
{
    [Required]
    [StringLength(200)]
    public string TwoFactorToken { get; set; } = string.Empty;
}

public class TwoFactorChallengeResponseDto
{
    public bool Requires2Fa { get; set; } = true;
    public string TwoFactorToken { get; set; } = string.Empty;
    public DateTime? TwoFactorExpiresAt { get; set; }
    public int TwoFactorResendAfterSeconds { get; set; }
}
