using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Application.DTOs.Auth;

public class GenerateOneTimeLinkRequestDto
{
    [Required]
    [RegularExpression("^(RESET|ACTIVATE)$", ErrorMessage = "Purpose must be RESET or ACTIVATE.")]
    public string Purpose { get; set; } = "RESET";
}

public class OneTimeLinkResponseDto
{
    public string Purpose { get; set; } = string.Empty;
    public string Link { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
}
