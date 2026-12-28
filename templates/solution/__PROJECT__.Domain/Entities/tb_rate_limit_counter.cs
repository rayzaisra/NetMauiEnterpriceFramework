using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace __PROJECT__.Domain.Entities;

public partial class tb_rate_limit_counter
{
    public long id { get; set; }

    [StringLength(255)]
    public string counter_key { get; set; } = string.Empty;

    [StringLength(50)]
    public string period { get; set; } = string.Empty;

    public long count { get; set; }

    public DateTime expires_at { get; set; }
}
