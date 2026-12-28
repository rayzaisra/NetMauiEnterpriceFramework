namespace __PROJECT__.Application.Common;

public sealed class ExportJobEnqueueResult
{
    public int StatusCode { get; init; }
    public string ResponseBody { get; init; } = string.Empty;
    public bool Replayed { get; init; }
}
