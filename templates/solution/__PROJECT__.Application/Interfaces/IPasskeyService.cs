using __PROJECT__.Application.DTOs.Auth;

namespace __PROJECT__.Application.Interfaces;

public interface IPasskeyService
{
    Task<PasskeyRegisterOptionsResponseDto> GetRegisterOptionsAsync(string userId, CancellationToken cancellationToken = default);
    Task<PasskeyCredentialDto> CompleteRegisterAsync(string userId, string? ipAddress, PasskeyRegisterCompleteRequestDto request, CancellationToken cancellationToken = default);
    Task<List<PasskeyCredentialDto>> ListCredentialsAsync(string actorUserId, string? targetUserId, CancellationToken cancellationToken = default);
    Task RevokeCredentialAsync(string actorUserId, long credentialId, string? reason, string? ipAddress, CancellationToken cancellationToken = default);
    Task<PasskeyStepUpOptionsResponseDto> GetStepUpOptionsAsync(string userId, PasskeyStepUpOptionsRequestDto request, CancellationToken cancellationToken = default);
    Task<PasskeyStepUpCompleteResponseDto> CompleteStepUpAsync(string userId, string? ipAddress, PasskeyStepUpCompleteRequestDto request, CancellationToken cancellationToken = default);
    Task<bool> ValidateStepUpGrantAsync(string userId, string purpose, string grantToken, CancellationToken cancellationToken = default);
}
