using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Application.DTOs.Auth;

public class ForgotPasswordRequestDto
{
    [Required]
    [StringLength(100)]
    public string UserIdOrEmail { get; set; } = string.Empty;
}

public class ResetPasswordRequestDto
{
    [Required]
    [StringLength(500)]
    public string Token { get; set; } = string.Empty;

    [Required]
    [StringLength(200)]
    public string NewPassword { get; set; } = string.Empty;

    [Required]
    [StringLength(200)]
    public string ConfirmNewPassword { get; set; } = string.Empty;
}

public class PasswordResetRequestResult
{
    public Guid? OutboxId { get; set; }
    public bool DeliveryConfigured { get; set; }
    public bool UserFound { get; set; }
}
