using System.ComponentModel.DataAnnotations;

using __PROJECT__.Application.Common;

namespace __PROJECT__.Application.DTOs.Auth;

public class LoginRequestDto
{
    [Required]
    [StringLength(100)]
    public string UserId { get; set; } = string.Empty;

    [Required]
    [StringLength(200)]
    public string Password { get; set; } = string.Empty;

    public bool RememberMe { get; set; }
}

public class LoginResponseDto
{
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public DateTime AccessTokenExpiry { get; set; }
    public DateTime RefreshTokenExpiry { get; set; }
    public UserResponseDto User { get; set; } = new();
    public string UrlDestination { get; set; } = "login";
    public bool IsPasswordExpiry { get; set; }
    public bool RequiresPasswordChange { get; set; }
    public string PasswordWarning { get; set; } = string.Empty;
    public bool Requires2Fa { get; set; }
    public string TwoFactorToken { get; set; } = string.Empty;
    public DateTime? TwoFactorExpiresAt { get; set; }
    public int TwoFactorResendAfterSeconds { get; set; }
}

public class FirstLoginPasswordDto
{
    [Required]
    [StringLength(100)]
    public string UserId { get; set; } = string.Empty;

    [Required]
    [StringLength(200)]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required]
    [StringLength(200)]
    public string NewPassword { get; set; } = string.Empty;

    [Required]
    [StringLength(200)]
    public string ConfirmNewPassword { get; set; } = string.Empty;
}

public class RefreshTokenRequestDto
{
    [Required]
    [StringLength(500)]
    public string RefreshToken { get; set; } = string.Empty;
}

public class LogoutRequestDto
{
    [StringLength(500)]
    public string? RefreshToken { get; set; }
}

public class ChangePasswordDto
{
    [Required]
    [StringLength(200)]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required]
    [StringLength(200)]
    public string NewPassword { get; set; } = string.Empty;

    [Required]
    [StringLength(200)]
    public string ConfirmNewPassword { get; set; } = string.Empty;
}

public class UpdateProfileDto
{
    [StringLength(128)]
    public string? RowVersion { get; set; }

    [StringLength(100)]
    public string? FullName { get; set; }

    [OptionalEmailAddress]
    [StringLength(100)]
    public string? Email { get; set; }

    [StringLength(20)]
    public string? PhoneNumber { get; set; }

    [StringLength(50)]
    public string? GenderId { get; set; }
}

public class UserResponseDto
{
    public string? RowVersion { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string? RoleId { get; set; }
    public string? RoleName { get; set; }
    public string? Email { get; set; }
    public string? PhoneNumber { get; set; }
    public string? GenderId { get; set; }
    public DateTime LastLoginDate { get; set; }
    public DateTime? LastPasswordChangeDate { get; set; }
    public string? LastIpAddress { get; set; }
    public bool CanAddEdit { get; set; }
    public bool CanDelete { get; set; }
    public bool CanReadOnly { get; set; }
    public bool IsActive { get; set; }
}

public class SessionTimeResponseDto
{
    public int RemainingSeconds { get; set; }
    public int IdleRemainingSeconds { get; set; }
    public int IdleTimeoutMinutes { get; set; }
    public int IdleWarningSeconds { get; set; }
}
