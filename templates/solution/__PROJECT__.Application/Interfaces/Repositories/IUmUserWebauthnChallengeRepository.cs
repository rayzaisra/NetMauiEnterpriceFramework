using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Application.Interfaces.Repositories;

public interface IUmUserWebauthnChallengeRepository
{
    Task AddAsync(um_user_webauthn_challenge entity, CancellationToken cancellationToken = default);
    Task<um_user_webauthn_challenge?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<um_user_webauthn_challenge?> GetActiveByGrantHashAsync(string grantHash, CancellationToken cancellationToken = default);
    Task InvalidateActiveForUserPurposeAsync(string userId, string purpose, DateTime usedAt, CancellationToken cancellationToken = default);
    Task<bool> TryConsumeAsync(Guid id, DateTime nowUtc, CancellationToken cancellationToken = default);
    Task<bool> TryConsumeGrantAsync(Guid id, string grantHash, DateTime nowUtc, CancellationToken cancellationToken = default);
}
