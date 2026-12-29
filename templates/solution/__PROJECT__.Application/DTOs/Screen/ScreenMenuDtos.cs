using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Application.DTOs.Screen;

public class ScreenMenuListItemDto
{
    public string Id { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsActive { get; set; }
    public int? StatusApproval { get; set; }
    public string? ScreenMenuChildId { get; set; }
    public string? ScreenMenuImportExcelProcessId { get; set; }
    public DateTime? ModifiedDate { get; set; }
}

public class ScreenMenuEditDto
{
    [StringLength(128)]
    public string? RowVersion { get; set; }

    [Required]
    [StringLength(100)]
    public string Id { get; set; } = string.Empty;

    [Required]
    [StringLength(500)]
    public string? Description { get; set; }

    public bool HasButtonLoad { get; set; }
    public bool HasButtonProcess { get; set; }
    public bool HasButtonGenerateTxt { get; set; }
    public bool HasButtonExportExcel { get; set; }
    public bool HasButtonAdd { get; set; }
    public bool HasButtonDelete { get; set; }
    public bool HasActionRow { get; set; }
    public bool HasButtonImportExcel { get; set; }

    [StringLength(100_000)]
    public string? FieldFilter { get; set; }

    [StringLength(100_000)]
    public string? QueryLoad { get; set; }

    [StringLength(10_000)]
    public string? QueryLoadParam { get; set; }

    [StringLength(100_000)]
    public string? QueryProcess { get; set; }

    [StringLength(10_000)]
    public string? QueryProcessParam { get; set; }

    [StringLength(100_000)]
    public string? QueryExportTxt { get; set; }

    [StringLength(10_000)]
    public string? QueryExportTxtParam { get; set; }

    [StringLength(100_000)]
    public string? QueryDelete { get; set; }

    [StringLength(10_000)]
    public string? QueryDeleteParam { get; set; }

    public bool IsActive { get; set; }

    [StringLength(100)]
    public string? ScreenMenuChildId { get; set; }

    [StringLength(100)]
    public string? ScreenMenuImportExcelProcessId { get; set; }

    public ScreenMenuChildEditDto? Child { get; set; }
    public ScreenMenuImportEditDto? Import { get; set; }
}

public class ScreenMenuChildEditDto
{
    [Required]
    [StringLength(100)]
    public string ScreenMenuChildId { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Description { get; set; }

    [StringLength(50)]
    public string? Type { get; set; }

    [StringLength(500)]
    public string? UrlAction { get; set; }

    [StringLength(1000)]
    public string? UrlActionParam { get; set; }

    [StringLength(100_000)]
    public string? ModalField { get; set; }

    [StringLength(100_000)]
    public string? ModalDetailFieldQuery { get; set; }

    [StringLength(10_000)]
    public string? ModalDetailFieldQueryParam { get; set; }

    [StringLength(100_000)]
    public string? ModalSaveProcessQuery { get; set; }

    [StringLength(10_000)]
    public string? ModalSaveProcessQueryParam { get; set; }

    public bool IsActive { get; set; }
}

public class ScreenMenuImportEditDto
{
    [Required]
    [StringLength(100)]
    public string ScreenMenuImportExcelProcessId { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Description { get; set; }

    [StringLength(128)]
    public string? TableName { get; set; }

    [StringLength(4000)]
    public string? FieldInput { get; set; }

    public bool WithApproval { get; set; }
    public bool IsActive { get; set; }
}
