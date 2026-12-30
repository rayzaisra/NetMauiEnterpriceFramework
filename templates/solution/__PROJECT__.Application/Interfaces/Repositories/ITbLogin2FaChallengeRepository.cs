using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Application.Interfaces.Repositories;

public interface ITbLogin2FaChallengeRepository
{
    Task AddAsync(tb_login_2fa_challenge entity, CancellationToken cancellationToken = default);

    Task<tb_login_2fa_challenge?> GetByChallengeHashAsync(
        string challengeHash,
        CancellationToken cancellationToken = default);

    Task InvalidateAllForUserAsync(
        string userId,
        DateTime usedAt,
        CancellationToken cancellationToken = default);

    Task<bool> TryConsumeAsync(
        Guid id,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);

    Task<int> IncrementAttemptAsync(
        Guid id,
        int maxAttempts,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);
}
