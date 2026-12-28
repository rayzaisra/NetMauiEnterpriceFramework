using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace __PROJECT__.Domain.Entities;

public partial class tb_export_job
{
    public Guid id { get; set; }

    [StringLength(100)]
    public string user_id { get; set; } = string.Empty;

    [StringLength(50)]
    public string? job_type { get; set; }

    [StringLength(260)]
    public string? file_name { get; set; }

    [StringLength(30)]
    public string? status { get; set; }

    public DateTime? created_date { get; set; }

    public DateTime? expires_date { get; set; }
}
