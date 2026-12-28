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

    public long? sign_count { get; set; }

    public DateTime? created_date { get; set; }

    public DateTime? last_used_date { get; set; }

    public bool? is_active { get; set; }
}
