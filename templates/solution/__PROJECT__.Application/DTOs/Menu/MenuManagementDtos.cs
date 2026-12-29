using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Application.DTOs.Menu;

public class MenuListItemDto
{
    public long Id { get; set; }
    public string MenuUnique { get; set; } = string.Empty;
    public string? MenuName { get; set; }
    public string? MenuUrl { get; set; }
    public string? ParentLevelId { get; set; }
    public string? MenuUniqueParent { get; set; }
    public string? ParentName { get; set; }
    public string? MenuIcon { get; set; }
    public string? MenuIconName { get; set; }
    public int? OrderSeq { get; set; }
    public string? ComponentType { get; set; }
    public bool IsActive { get; set; }
    public int? StatusApproval { get; set; }
}

public class MenuEditDto
{
    [StringLength(128)]
    public string? RowVersion { get; set; }

    public long Id { get; set; }

    [Required]
    [StringLength(100)]
    public string MenuUnique { get; set; } = string.Empty;

    [Required]
    [StringLength(100)]
    public string? MenuName { get; set; }

    [StringLength(500)]
    public string? MenuUrl { get; set; }

    [StringLength(10)]
    public string? ParentLevelId { get; set; }

    [StringLength(100)]
    public string? MenuUniqueParent { get; set; }

    [StringLength(100)]
    public string? MenuIcon { get; set; }

    [Range(0, 1_000_000)]
    public int? OrderSeq { get; set; }

    [StringLength(100)]
    public string? ComponentType { get; set; }

    public bool IsActive { get; set; } = true;
}

public class MenuTreeItemDto
{
    public long Id { get; set; }
    public string MenuUnique { get; set; } = string.Empty;
    public string? MenuName { get; set; }
    public string? MenuIcon { get; set; }
    public string? ParentLevelId { get; set; }
    public string? MenuUniqueParent { get; set; }
    public int? OrderSeq { get; set; }
    public List<MenuTreeItemDto> Children { get; set; } = new();
}

public class MenuMapDto
{
    [StringLength(128)]
    public string? RowVersion { get; set; }

    [Required]
    [StringLength(100)]
    public string GroupId { get; set; } = string.Empty;

    [Required]
    [MaxLength(1000)]
    public List<long> MenuIds { get; set; } = new();
}
