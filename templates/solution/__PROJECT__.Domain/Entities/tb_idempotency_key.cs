using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace __PROJECT__.Domain.Entities;

public partial class tb_idempotency_key
{
    public Guid id { get; set; }

    [StringLength(100)]
    public string user_id { get; set; } = string.Empty;

    [StringLength(10)]
    public string method { get; set; } = string.Empty;

    [StringLength(400)]
    public string path { get; set; } = string.Empty;

    [StringLength(128)]
    public string key { get; set; } = string.Empty;

    [StringLength(128)]
    public string request_hash { get; set; } = string.Empty;

    public int status_code { get; set; }

    public string? response_body { get; set; }

    public DateTime? created_date { get; set; }

    public DateTime? expires_date { get; set; }
}
