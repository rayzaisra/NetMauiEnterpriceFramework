using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Domain.Entities;

namespace __PROJECT__.Application.Interfaces;

public interface IAccountActivationService
{
    Task RequestActivationAsync(
        um_user_app user,
        string? publicBaseUrl = null,
        CancellationToken cancellationToken = default);

    Task<bool> ValidateTokenAsync(string token, CancellationToken cancellationToken = default);

    Task<BaseGeneralResponse> ActivateAsync(
        string token,
        string newPassword,
        string confirmNewPassword,
        CancellationToken cancellationToken = default);
}
