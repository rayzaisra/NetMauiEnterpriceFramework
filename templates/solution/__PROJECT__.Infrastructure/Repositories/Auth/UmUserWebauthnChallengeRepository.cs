using Microsoft.EntityFrameworkCore;

using __PROJECT__.Application.Interfaces.Repositories;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Infrastructure.Data;

namespace __PROJECT__.Infrastructure.Repositories.Auth;

public class UmUserWebauthnChallengeRepository : IUmUserWebauthnChallengeRepository
{
    private readonly __PROJECT__DbContext _context;

    public UmUserWebauthnChallengeRepository(__PROJECT__DbContext context) => _context = context;

    public Task AddAsync(um_user_webauthn_challenge entity, CancellationToken cancellationToken = default)
        => _context.um_user_webauthn_challenge.AddAsync(entity, cancellationToken).AsTask();

    public Task<um_user_webauthn_challenge?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        => _context.um_user_webauthn_challenge.FirstOrDefaultAsync(e => e.id == id, cancellationToken);

    public Task<um_user_webauthn_challenge?> GetActiveByGrantHashAsync(string grantHash, CancellationToken cancellationToken = default)
        => _context.um_user_webauthn_challenge.FirstOrDefaultAsync(
            e => e.step_up_grant_hash == grantHash && e.used_at == null,
            cancellationToken);

    public Task InvalidateActiveForUserPurposeAsync(string userId, string purpose, DateTime usedAt, CancellationToken cancellationToken = default)
        => _context.um_user_webauthn_challenge
            .Where(e => e.user_id == userId && e.purpose == purpose && e.used_at == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(e => e.used_at, (DateTime?)usedAt), cancellationToken);

    public async Task<bool> TryConsumeAsync(Guid id, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var affected = await _context.um_user_webauthn_challenge
            .Where(e => e.id == id && e.used_at == null && e.expires_at > nowUtc)
            .ExecuteUpdateAsync(setters => setters.SetProperty(e => e.used_at, (DateTime?)nowUtc), cancellationToken);
        return affected == 1;
    }

    public async Task<bool> TryConsumeGrantAsync(Guid id, string grantHash, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        var affected = await _context.um_user_webauthn_challenge
            .Where(e => e.id == id
                        && e.step_up_grant_hash == grantHash
                        && e.used_at == null
                        && e.expires_at > nowUtc)
            .ExecuteUpdateAsync(setters => setters.SetProperty(e => e.used_at, (DateTime?)nowUtc), cancellationToken);
        return affected == 1;
    }
}
