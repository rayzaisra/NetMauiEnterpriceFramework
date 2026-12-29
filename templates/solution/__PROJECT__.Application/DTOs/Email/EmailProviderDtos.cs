using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Application.DTOs.Email;

public class EmailProviderDto
{
    public int Id { get; set; }

    [Required]
    [StringLength(20)]
    public string ProviderType { get; set; } = "SMTP";

    [StringLength(100)]
    public string? ProviderName { get; set; }

    [Required]
    [EmailAddress]
    [StringLength(100)]
    public string? FromEmail { get; set; }

    [StringLength(100)]
    public string? FromName { get; set; }

    [Range(0, 10_000)]
    public int Priority { get; set; } = 100;

    public bool IsActive { get; set; } = true;

    [StringLength(255)]
    public string? Host { get; set; }

    [Range(1, 65_535)]
    public int Port { get; set; } = 587;

    public bool EnableSsl { get; set; } = true;

    [StringLength(200)]
    public string? Username { get; set; }

    public bool HasPassword { get; set; }

    [StringLength(2000)]
    public string? Password { get; set; }

    [StringLength(500)]
    public string? ClientId { get; set; }

    public bool HasClientSecret { get; set; }
    public bool HasRefreshToken { get; set; }

    [StringLength(4000)]
    public string? ClientSecret { get; set; }

    [StringLength(4000)]
    public string? RefreshToken { get; set; }

    public DateTime? LastTestedAt { get; set; }
    public string? LastTestStatus { get; set; }
    public string? LastTestMessage { get; set; }
}
