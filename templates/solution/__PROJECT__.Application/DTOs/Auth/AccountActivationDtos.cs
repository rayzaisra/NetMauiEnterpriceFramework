using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Application.DTOs.Auth;

public class ActivateAccountRequestDto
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
