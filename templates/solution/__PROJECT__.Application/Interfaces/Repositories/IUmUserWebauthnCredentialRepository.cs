using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Application.Interfaces.Repositories;

public interface IUmUserWebauthnCredentialRepository
{
    Task<List<um_user_webauthn_credential>> GetByUserIdAsync(string userId, CancellationToken cancellationToken = default);
    Task<List<um_user_webauthn_credential>> GetActiveByUserIdAsync(string userId, CancellationToken cancellationToken = default);
    Task<um_user_webauthn_credential?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<um_user_webauthn_credential?> GetByCredentialIdAsync(byte[] credentialId, CancellationToken cancellationToken = default);
    Task<bool> ExistsByCredentialIdAsync(byte[] credentialId, CancellationToken cancellationToken = default);
    Task AddAsync(um_user_webauthn_credential entity, CancellationToken cancellationToken = default);
    Task UpdateAsync(um_user_webauthn_credential entity, CancellationToken cancellationToken = default);
}
