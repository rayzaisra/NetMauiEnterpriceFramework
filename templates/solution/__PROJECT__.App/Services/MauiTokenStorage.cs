using Microsoft.Maui.Storage;

using __PROJECT__.Shared.Services.Interfaces;

namespace __PROJECT__.App.Services;

public class MauiTokenStorage : ITokenStorage
{
    private const string AccessTokenKey = "pc_access_token";
    private const string RefreshTokenKey = "pc_refresh_token";
    private const string RememberMeKey = "pc_remember_me";
    private const string TwoFactorTokenKey = "pc_2fa_token";
    private const string TwoFactorExpiresKey = "pc_2fa_expires";

    public Task<string?> GetAccessTokenAsync()
        => SecureStorage.Default.GetAsync(AccessTokenKey);

    public Task SetAccessTokenAsync(string token)
        => SecureStorage.Default.SetAsync(AccessTokenKey, token);

    public Task<string?> GetRefreshTokenAsync()
        => SecureStorage.Default.GetAsync(RefreshTokenKey);

    public Task SetRefreshTokenAsync(string token)
        => SecureStorage.Default.SetAsync(RefreshTokenKey, token);

    public Task SetRememberMeAsync(bool remember)
        => SecureStorage.Default.SetAsync(RememberMeKey, remember ? "1" : "0");

    public Task RemoveTokensAsync()
    {
        SecureStorage.Default.Remove(AccessTokenKey);
        SecureStorage.Default.Remove(RefreshTokenKey);
        SecureStorage.Default.Remove(RememberMeKey);
        SecureStorage.Default.Remove(TwoFactorTokenKey);
        SecureStorage.Default.Remove(TwoFactorExpiresKey);
        return Task.CompletedTask;
    }

    public Task<string?> GetTwoFactorTokenAsync()
        => SecureStorage.Default.GetAsync(TwoFactorTokenKey);

    public async Task<DateTime?> GetTwoFactorExpiresAtAsync()
    {
        var value = await SecureStorage.Default.GetAsync(TwoFactorExpiresKey);
        return DateTime.TryParse(
            value,
            null,
            System.Globalization.DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : null;
    }

    public async Task SetTwoFactorChallengeAsync(string token, DateTime expiresAtUtc)
    {
        await SecureStorage.Default.SetAsync(TwoFactorTokenKey, token);
        await SecureStorage.Default.SetAsync(
            TwoFactorExpiresKey,
            expiresAtUtc.ToUniversalTime().ToString("O"));
    }

    public Task RemoveTwoFactorChallengeAsync()
    {
        SecureStorage.Default.Remove(TwoFactorTokenKey);
        SecureStorage.Default.Remove(TwoFactorExpiresKey);
        return Task.CompletedTask;
    }
}
