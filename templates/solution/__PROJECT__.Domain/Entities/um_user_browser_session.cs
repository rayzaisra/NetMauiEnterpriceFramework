using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace __PROJECT__.Domain.Entities;

public partial class um_user_browser_session
{
    public long id { get; set; }

    [StringLength(128)]
    public string browser_id { get; set; } = string.Empty;

    [StringLength(100)]
    public string user_id { get; set; } = string.Empty;

    [StringLength(100)]
    public string? session_id { get; set; }

    public bool? is_active { get; set; }

    public DateTime? last_activity { get; set; }

    public DateTime? created_date { get; set; }

    public DateTime? ended_date { get; set; }
}
