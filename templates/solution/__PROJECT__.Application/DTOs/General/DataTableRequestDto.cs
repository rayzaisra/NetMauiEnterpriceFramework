using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Application.DTOs.General;

public class DataTableRequestDto
{
    [Range(1, 1_000_000)]
    public int PageNumber { get; set; } = 1;

    [Range(1, 1_000)]
    public int PageSize { get; set; } = 10;

    [StringLength(200)]
    public string? SearchTerm { get; set; }

    [StringLength(100)]
    public string? SortColumn { get; set; }

    [RegularExpression("(?i)^(asc|desc)?$")]
    [StringLength(10)]
    public string? SortDirection { get; set; } = "asc";
}

public class GeneralListResponseDto<T>
{
    public List<T> Data { get; set; } = new();
    public int TotalCount { get; set; }
}

public class DropdownItemDto
{
    public string Value { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}
