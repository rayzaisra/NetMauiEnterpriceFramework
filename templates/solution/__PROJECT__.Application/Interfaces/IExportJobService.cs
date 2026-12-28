using __PROJECT__.Application.Common;
using __PROJECT__.Application.DTOs.Export;

namespace __PROJECT__.Application.Interfaces;

public interface IExportJobService
{
    Task<ExportJobEnqueueResult> EnqueueAsync(
        ExportJobEnqueueRequest request,
        Func<string, Guid, string, Task> enqueue,
        CancellationToken cancellationToken = default);
    Task<ExportStatusDto?> GetStatusAsync(
        string jobId,
        string userId,
        CancellationToken cancellationToken = default);
    Task<string?> GetDownloadableFileNameAsync(
        string jobId,
        string userId,
        CancellationToken cancellationToken = default);
    Task<string?> GetDownloadableFileNameByFileNameAsync(
        string fileName,
        string userId,
        CancellationToken cancellationToken = default);
    Task<bool> TryMarkProcessingAsync(Guid jobId, CancellationToken cancellationToken = default);
    Task MarkCompletedAsync(Guid jobId, CancellationToken cancellationToken = default);
    Task MarkFailedAsync(Guid jobId, CancellationToken cancellationToken = default);
    Task<int> CleanupExpiredAsync(CancellationToken cancellationToken = default);
}
