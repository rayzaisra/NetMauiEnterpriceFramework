using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Application.DTOs.Auth;

public class PasskeyCredentialDto
{
    public long Id { get; set; }
    public string CredentialId { get; set; } = string.Empty;
    public string? FriendlyName { get; set; }
    public DateTime? CreatedDate { get; set; }
    public DateTime? LastUsedDate { get; set; }
    public bool IsActive { get; set; }
}

public class PasskeyRegisterOptionsResponseDto
{
    public string ChallengeId { get; set; } = string.Empty;
    public string OptionsJson { get; set; } = string.Empty;
}

public class PasskeyRegisterCompleteRequestDto
{
    [Required]
    public string ChallengeId { get; set; } = string.Empty;

    [Required]
    public string AttestationJson { get; set; } = string.Empty;

    [StringLength(200)]
    public string? FriendlyName { get; set; }
}

public class PasskeyStepUpOptionsRequestDto
{
    [StringLength(100)]
    public string Purpose { get; set; } = "admin_critical";
}

public class PasskeyStepUpOptionsResponseDto
{
    public string ChallengeId { get; set; } = string.Empty;
    public string OptionsJson { get; set; } = string.Empty;
}

public class PasskeyStepUpCompleteRequestDto
{
    [Required]
    public string ChallengeId { get; set; } = string.Empty;

    [Required]
    public string AssertionJson { get; set; } = string.Empty;
}

public class PasskeyStepUpCompleteResponseDto
{
    public string StepUpToken { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
}

public class PasskeyRevokeRequestDto
{
    [StringLength(500)]
    public string? Reason { get; set; }
}
