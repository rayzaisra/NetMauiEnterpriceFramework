using Microsoft.EntityFrameworkCore;

using __PROJECT__.Application.Interfaces.Repositories;
using __PROJECT__.Domain.Entities;
using __PROJECT__.Infrastructure.Data;

namespace __PROJECT__.Infrastructure.Repositories.Auth;

public class UmUserWebauthnCredentialRepository : IUmUserWebauthnCredentialRepository
{
    private readonly __PROJECT__DbContext _context;

    public UmUserWebauthnCredentialRepository(__PROJECT__DbContext context) => _context = context;

    public Task<List<um_user_webauthn_credential>> GetByUserIdAsync(string userId, CancellationToken cancellationToken = default)
        => _context.um_user_webauthn_credential
            .Where(e => e.user_id == userId)
            .OrderByDescending(e => e.created_date)
            .ToListAsync(cancellationToken);

    public Task<List<um_user_webauthn_credential>> GetActiveByUserIdAsync(string userId, CancellationToken cancellationToken = default)
        => _context.um_user_webauthn_credential
            .Where(e => e.user_id == userId && e.is_active == true)
            .OrderByDescending(e => e.created_date)
            .ToListAsync(cancellationToken);

    public Task<um_user_webauthn_credential?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
        => _context.um_user_webauthn_credential.FirstOrDefaultAsync(e => e.id == id, cancellationToken);

    public Task<um_user_webauthn_credential?> GetByCredentialIdAsync(byte[] credentialId, CancellationToken cancellationToken = default)
        => _context.um_user_webauthn_credential.FirstOrDefaultAsync(e => e.credential_id == credentialId, cancellationToken);

    public Task<bool> ExistsByCredentialIdAsync(byte[] credentialId, CancellationToken cancellationToken = default)
        => _context.um_user_webauthn_credential.AnyAsync(e => e.credential_id == credentialId, cancellationToken);

    public Task AddAsync(um_user_webauthn_credential entity, CancellationToken cancellationToken = default)
        => _context.um_user_webauthn_credential.AddAsync(entity, cancellationToken).AsTask();

    public Task UpdateAsync(um_user_webauthn_credential entity, CancellationToken cancellationToken = default)
    {
        _context.um_user_webauthn_credential.Update(entity);
        return Task.CompletedTask;
    }
}
