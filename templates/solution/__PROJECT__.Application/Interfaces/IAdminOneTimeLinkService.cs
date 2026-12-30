using __PROJECT__.Application.DTOs.Auth;

namespace __PROJECT__.Application.Interfaces;

public interface IAdminOneTimeLinkService
{
    Task<OneTimeLinkResponseDto> GenerateAsync(
        string actorUserId,
        string targetUserId,
        string purpose,
        string? actorIpAddress,
        string? publicBaseUrl,
        CancellationToken cancellationToken = default);
}
