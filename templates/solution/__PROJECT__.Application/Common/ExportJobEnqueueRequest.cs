namespace __PROJECT__.Application.Common;

public sealed class ExportJobEnqueueRequest
{
    public string UserId { get; init; } = string.Empty;
    public string JobType { get; init; } = string.Empty;
    public string FileNamePattern { get; init; } = string.Empty;
    public string Method { get; init; } = "POST";
    public string Path { get; init; } = string.Empty;
    public string RequestHash { get; init; } = string.Empty;
    public string? IdempotencyKey { get; init; }
}
