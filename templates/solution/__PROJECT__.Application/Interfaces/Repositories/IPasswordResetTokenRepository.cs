using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Application.Interfaces.Repositories;

public interface IPasswordResetTokenRepository
{
    Task<List<tb_password_reset_token>> GetUnusedByUserAsync(
        string userId,
        string? purpose = null,
        CancellationToken cancellationToken = default);

    Task<tb_password_reset_token?> GetValidByHashAsync(
        string tokenHash,
        string? purpose = null,
        CancellationToken cancellationToken = default);

    Task<bool> AnyValidByHashAsync(
        string tokenHash,
        string? purpose = null,
        CancellationToken cancellationToken = default);

    Task<tb_password_reset_token?> TryConsumeAsync(
        string tokenHash,
        string purpose,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);

    Task<int> InvalidateAllForUserAsync(
        string userId,
        string? purpose = null,
        DateTime? usedAt = null,
        CancellationToken cancellationToken = default);

    Task AddAsync(tb_password_reset_token entity, CancellationToken cancellationToken = default);
}
