namespace __PROJECT__.Shared.Services.Interfaces;

public interface ITokenStorage
{
    Task<string?> GetAccessTokenAsync();
    Task SetAccessTokenAsync(string token);
    Task<string?> GetRefreshTokenAsync();
    Task SetRefreshTokenAsync(string token);
    Task SetRememberMeAsync(bool remember);
    Task RemoveTokensAsync();
    Task<string?> GetTwoFactorTokenAsync();
    Task<DateTime?> GetTwoFactorExpiresAtAsync();
    Task SetTwoFactorChallengeAsync(string token, DateTime expiresAtUtc);
    Task RemoveTwoFactorChallengeAsync();
}

public interface INotifyAuthenticationState
{
    void NotifyUserLogin(string userId);
    void NotifyUserLogout();
}
