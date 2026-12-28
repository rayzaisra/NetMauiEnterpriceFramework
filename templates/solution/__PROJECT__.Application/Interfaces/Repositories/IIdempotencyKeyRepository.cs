using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Application.Interfaces.Repositories;

public interface IIdempotencyKeyRepository
{
    Task<tb_idempotency_key?> GetAsync(
        string userId,
        string method,
        string path,
        string key,
        CancellationToken cancellationToken = default);
    Task<bool> TryInsertAsync(tb_idempotency_key entity, CancellationToken cancellationToken = default);
    Task<bool> TryUpdateResponseAsync(
        Guid id,
        int statusCode,
        string responseBody,
        CancellationToken cancellationToken = default);
    Task<int> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
    Task<int> DeleteExpiredAsync(DateTime now, CancellationToken cancellationToken = default);
}
