namespace __PROJECT__.Infrastructure.Options;

public sealed class ExportOptions
{
    public const string SectionName = "Export";

    public int MaxExportRows { get; set; } = 5000;
    public int RetentionHours { get; set; } = 24;
    public int MaxActiveJobsPerUser { get; set; } = 5;

    public int EffectiveMaxExportRows => Math.Clamp(MaxExportRows, 1, 50000);
    public int EffectiveRetentionHours => Math.Clamp(RetentionHours, 1, 720);
    public int EffectiveMaxActiveJobsPerUser => Math.Clamp(MaxActiveJobsPerUser, 1, 100);
}
