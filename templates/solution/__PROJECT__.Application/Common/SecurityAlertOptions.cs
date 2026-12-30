namespace __PROJECT__.Application.Common;

public class SecurityAlertOptions
{
    public bool Enabled { get; set; } = true;
    public int IntervalMinutes { get; set; } = 5;
    public int WindowMinutes { get; set; } = 5;
    public int CooldownMinutes { get; set; } = 30;
    public int AuthFailureThreshold { get; set; } = 20;
    public int ClientErrorThreshold { get; set; } = 100;
    public int ServerErrorThreshold { get; set; } = 10;
    public int SensitiveAuditThreshold { get; set; } = 1;
    public int EmailFailureThreshold { get; set; } = 3;
    public int ExportRequestThreshold { get; set; } = 30;
}
