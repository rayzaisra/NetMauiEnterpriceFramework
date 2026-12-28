using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace __PROJECT__.Domain.Entities;

public partial class tb_login_2fa_challenge
{
    public Guid id { get; set; }

    [StringLength(100)]
    public string user_id { get; set; } = string.Empty;

    [StringLength(128)]
    public string challenge_hash { get; set; } = string.Empty;

    [StringLength(128)]
    public string otp_hash { get; set; } = string.Empty;

    public DateTime expires_at { get; set; }

    public DateTime? used_at { get; set; }

    public int attempt_count { get; set; }

    [StringLength(64)]
    public string? created_by_ip { get; set; }

    public DateTime? created_date { get; set; }
}
