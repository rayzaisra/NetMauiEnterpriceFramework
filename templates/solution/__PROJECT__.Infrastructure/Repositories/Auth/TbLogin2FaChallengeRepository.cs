using Microsoft.EntityFrameworkCore;

using __PROJECT__.Application.Interfaces.Repositories;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Infrastructure.Data;

namespace __PROJECT__.Infrastructure.Repositories.Auth;

public class TbLogin2FaChallengeRepository : ITbLogin2FaChallengeRepository
{
    private readonly __PROJECT__DbContext _context;

    public TbLogin2FaChallengeRepository(__PROJECT__DbContext context) => _context = context;

    public Task AddAsync(
        tb_login_2fa_challenge entity,
        CancellationToken cancellationToken = default)
        => _context.tb_login_2fa_challenge.AddAsync(entity, cancellationToken).AsTask();

    public Task<tb_login_2fa_challenge?> GetByChallengeHashAsync(
        string challengeHash,
        CancellationToken cancellationToken = default)
        => _context.tb_login_2fa_challenge.FirstOrDefaultAsync(
            e => e.challenge_hash == challengeHash,
            cancellationToken);

    public Task InvalidateAllForUserAsync(
        string userId,
        DateTime usedAt,
        CancellationToken cancellationToken = default)
        => _context.tb_login_2fa_challenge
            .Where(e => e.user_id == userId && e.used_at == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(e => e.used_at, (DateTime?)usedAt),
                cancellationToken);

    public async Task<bool> TryConsumeAsync(
        Guid id,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        var affected = await _context.tb_login_2fa_challenge
            .Where(e => e.id == id
                        && e.used_at == null
                        && e.expires_at > nowUtc)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(e => e.used_at, (DateTime?)nowUtc),
                cancellationToken);

        return affected == 1;
    }

    public Task<int> IncrementAttemptAsync(
        Guid id,
        int maxAttempts,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
        => _context.tb_login_2fa_challenge
            .Where(e => e.id == id && e.used_at == null && e.expires_at > nowUtc)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(e => e.attempt_count, e => e.attempt_count + 1)
                    .SetProperty(
                        e => e.used_at,
                        e => e.attempt_count + 1 >= maxAttempts ? (DateTime?)nowUtc : e.used_at),
                cancellationToken);
}
