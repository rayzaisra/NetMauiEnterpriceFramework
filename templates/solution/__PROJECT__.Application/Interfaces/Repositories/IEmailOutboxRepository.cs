using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Application.Interfaces.Repositories;

public interface IEmailOutboxRepository
{
    Task AddAsync(tb_email_outbox entity, CancellationToken cancellationToken = default);
    Task UpdateAsync(tb_email_outbox entity, CancellationToken cancellationToken = default);
    Task<List<tb_email_outbox>> GetPendingAsync(
        DateTime now,
        int maxItems,
        CancellationToken cancellationToken = default);
    Task<List<tb_email_outbox>> ClaimPendingAsync(
        string claimId,
        DateTime nowUtc,
        int maxItems,
        TimeSpan lockDuration,
        int maxAttempts,
        CancellationToken cancellationToken = default);
    Task<int> ScrubFinalizedBodiesAsync(CancellationToken cancellationToken = default);
}
