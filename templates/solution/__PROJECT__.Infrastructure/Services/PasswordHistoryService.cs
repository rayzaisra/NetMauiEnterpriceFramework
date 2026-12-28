using __PROJECT__.Application.Interfaces;
using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Infrastructure.Services;

public class PasswordHistoryService : IPasswordHistoryService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPasswordHasherService _passwordHasher;
    private readonly ISecurityPolicyProvider _securityPolicyProvider;

    public PasswordHistoryService(
        IUnitOfWork unitOfWork,
        IPasswordHasherService passwordHasher,
        ISecurityPolicyProvider securityPolicyProvider)
    {
        _unitOfWork = unitOfWork;
        _passwordHasher = passwordHasher;
        _securityPolicyProvider = securityPolicyProvider;
    }

    public async Task<bool> IsPasswordReusedAsync(
        string userId,
        string? currentHash,
        string candidatePassword,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(currentHash)
            && _passwordHasher.ValidatePassword(candidatePassword, currentHash))
        {
            return true;
        }

        var settings = await _securityPolicyProvider.GetAsync(cancellationToken);
        if (settings.PasswordHistoryCount <= 0)
        {
            return false;
        }

        var history = await _unitOfWork.UserPasswordHistory.GetRecentByUserAsync(
            userId,
            settings.PasswordHistoryCount,
            cancellationToken);
        return history.Any(entry => _passwordHasher.ValidatePassword(candidatePassword, entry.password_hash));
    }

    public async Task RecordPasswordAsync(
        string userId,
        string? previousHash,
        string? createdBy,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(previousHash))
        {
            return;
        }

        await _unitOfWork.UserPasswordHistory.AddAsync(new um_user_password_history
        {
            user_id = userId,
            password_hash = previousHash,
            created_by = createdBy,
            created_date = DateTime.Now,
        }, cancellationToken);
    }
}
