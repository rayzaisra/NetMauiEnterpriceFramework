using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace __PROJECT__.Domain.Entities;

public partial class um_user_webauthn_credential
{
    public long id { get; set; }

    [StringLength(100)]
    public string user_id { get; set; } = string.Empty;

    [MaxLength(1024)]
    [Column(TypeName = "varbinary(1024)")]
    public byte[] credential_id { get; set; } = Array.Empty<byte>();

    [Column(TypeName = "varbinary(max)")]
    public byte[]? public_key { get; set; }

    public byte[]? user_handle { get; set; }

    public long? sign_count { get; set; }

    [StringLength(64)]
    public string? cred_type { get; set; }

    public Guid? aa_guid { get; set; }

    [StringLength(64)]
    public string? attestation_format { get; set; }

    public string? transports_json { get; set; }

    [StringLength(200)]
    public string? friendly_name { get; set; }

    [StringLength(64)]
    public string? created_by_ip { get; set; }

    public DateTime? created_date { get; set; }

    public DateTime? last_used_date { get; set; }

    public DateTime? revoked_date { get; set; }

    [StringLength(100)]
    public string? revoked_by { get; set; }

    public bool? is_active { get; set; }
}
