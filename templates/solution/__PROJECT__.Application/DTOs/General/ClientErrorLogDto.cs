using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Application.DTOs.General;

public class ClientErrorLogDto
{
    [StringLength(100)]
    public string Source { get; set; } = "Client";

    [Required]
    [StringLength(16000)]
    public string Message { get; set; } = string.Empty;

    [StringLength(16000)]
    public string? StackTrace { get; set; }

    [StringLength(100)]
    public string? UserId { get; set; }

    [StringLength(50)]
    public string? Platform { get; set; }
}
