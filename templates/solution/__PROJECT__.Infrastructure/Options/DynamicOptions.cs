namespace __PROJECT__.Infrastructure.Options;

public sealed class DynamicOptions
{
    public const string SectionName = "Dynamic";

    public int CommandTimeoutSeconds { get; set; } = 120;

    public int EffectiveCommandTimeoutSeconds => Math.Clamp(CommandTimeoutSeconds, 5, 600);
}
