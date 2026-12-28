using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Application.Interfaces.Repositories;

public interface IExportJobRepository
{
    Task AddAsync(tb_export_job entity, CancellationToken cancellationToken = default);
    Task<tb_export_job?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<tb_export_job?> GetByFileNameAsync(string fileName, CancellationToken cancellationToken = default);
    Task<int> CountActiveByUserAsync(string userId, DateTime now, CancellationToken cancellationToken = default);
    Task<bool> TryMarkProcessingAsync(Guid id, DateTime now, CancellationToken cancellationToken = default);
    Task MarkCompletedAsync(Guid id, CancellationToken cancellationToken = default);
    Task MarkFailedAsync(Guid id, CancellationToken cancellationToken = default);
    Task<List<tb_export_job>> GetExpiredAsync(DateTime now, int maxItems, CancellationToken cancellationToken = default);
    Task<int> DeleteByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);
}
