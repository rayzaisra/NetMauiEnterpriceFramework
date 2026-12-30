using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Domain.Entities;

public partial class um_user_webauthn_challenge
{
    public Guid id { get; set; }

    [StringLength(100)]
    public string user_id { get; set; } = string.Empty;

    [StringLength(50)]
    public string purpose { get; set; } = string.Empty;

    [StringLength(256)]
    public string challenge { get; set; } = string.Empty;

    public string options_json { get; set; } = string.Empty;

    [StringLength(128)]
    public string? step_up_grant_hash { get; set; }

    public DateTime expires_at { get; set; }

    public DateTime? used_at { get; set; }

    public DateTime? created_date { get; set; }

    [StringLength(64)]
    public string? created_by_ip { get; set; }
}
