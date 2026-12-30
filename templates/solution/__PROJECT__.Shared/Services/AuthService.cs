using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net;

using __PROJECT__.Application.DTOs.Auth;
using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Shared.Services.Interfaces;

namespace __PROJECT__.Shared.Services;

public class AuthService
{
    public const string UniformLoginError = "We couldn't sign you in. Please check your username and password, then try again.";
    public const string UniformTwoFactorError = "We couldn't verify that code. Please check the code and try again.";
    public const string TwoFactorSessionInvalidError = "Verification session is invalid or has expired. Please sign in again.";
    public const string TwoFactorResendCooldownError = "Please wait before requesting another verification code.";
    public const string BrowserBoundToOtherAccountError =
        "This browser is already linked to another account. Please sign out from that account first.";
    private const string BrowserIdHeaderName = "X-Browser-Id";
    private const string BrowserIdIssuedHeaderName = "X-Browser-Id-Issued";

    private readonly HttpClient _httpClient;
    private readonly ITokenStorage _tokenStorage;
    private readonly IBrowserIdStorage? _browserIdStorage;

    public AuthService(
        HttpClient httpClient,
        ITokenStorage tokenStorage,
        IBrowserIdStorage? browserIdStorage = null)
    {
        _httpClient = httpClient;
        _tokenStorage = tokenStorage;
        _browserIdStorage = browserIdStorage;
    }

    public async Task<LoginResponseDto?> LoginAsync(LoginRequestDto request)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/auth/login")
        {
            Content = JsonContent.Create(request),
        };
        await AttachBrowserIdAsync(message);
        var response = await _httpClient.SendAsync(message);
        await CaptureIssuedBrowserIdAsync(response);
        if (response.IsSuccessStatusCode)
        {
            return await response.Content.ReadFromJsonAsync<LoginResponseDto>();
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new Exception(await ReadBrowserAwareLoginErrorAsync(response));
        }

        throw new Exception(await ReadErrorAsync(response));
    }

    public async Task<LoginResponseDto?> VerifyTwoFactorAsync(VerifyTwoFactorRequestDto request)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/auth/2fa/verify")
        {
            Content = JsonContent.Create(request),
        };
        await AttachBrowserIdAsync(message);
        var response = await _httpClient.SendAsync(message);
        await CaptureIssuedBrowserIdAsync(response);
        if (response.IsSuccessStatusCode)
        {
            return await response.Content.ReadFromJsonAsync<LoginResponseDto>();
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new Exception(await ReadBrowserAwareTwoFactorErrorAsync(response));
        }

        throw new Exception(await ReadErrorAsync(response));
    }

    public async Task<TwoFactorChallengeResponseDto?> ResendTwoFactorAsync(string twoFactorToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/auth/2fa/resend")
        {
            Content = JsonContent.Create(new ResendTwoFactorRequestDto { TwoFactorToken = twoFactorToken }),
        };
        await AttachBrowserIdAsync(message);
        var response = await _httpClient.SendAsync(message);
        await CaptureIssuedBrowserIdAsync(response);
        if (response.IsSuccessStatusCode)
        {
            return await response.Content.ReadFromJsonAsync<TwoFactorChallengeResponseDto>();
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new Exception(TwoFactorSessionInvalidError);
        }

        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new Exception(TwoFactorResendCooldownError);
        }

        throw new Exception(await ReadErrorAsync(response));
    }

    public async Task<LoginResponseDto?> RefreshTokenAsync(string refreshToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/auth/refresh")
        {
            Content = JsonContent.Create(new { refreshToken }),
        };
        await AttachBrowserIdAsync(message);
        var response = await _httpClient.SendAsync(message);
        await CaptureIssuedBrowserIdAsync(response);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadFromJsonAsync<LoginResponseDto>();
    }

    public async Task<UserResponseDto?> GetCurrentUserAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/auth/me");
        await AttachTokenAsync(request);

        var response = await _httpClient.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var wrapper = await response.Content.ReadFromJsonAsync<ApiResponse<UserResponseDto>>();
        return wrapper?.Data;
    }

    public async Task<UserResponseDto?> UpdateProfileAsync(UpdateProfileDto request)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, "api/auth/profile")
        {
            Content = JsonContent.Create(request),
        };
        await AttachTokenAsync(message);

        var response = await _httpClient.SendAsync(message);
        if (!response.IsSuccessStatusCode)
        {
            throw new Exception(await ReadErrorAsync(response));
        }

        var wrapper = await response.Content.ReadFromJsonAsync<ApiResponse<UserResponseDto>>();
        return wrapper?.Data;
    }

    public async Task RequestPasswordResetAsync(string userIdOrEmail)
    {
        var response = await _httpClient.PostAsJsonAsync("api/auth/forgot-password", new ForgotPasswordRequestDto
        {
            UserIdOrEmail = userIdOrEmail,
        });
        if (!response.IsSuccessStatusCode)
        {
            throw new Exception(await ReadErrorAsync(response));
        }
    }

    public async Task<bool> ValidatePasswordResetTokenAsync(string token)
    {
        var wrapper = await _httpClient.GetFromJsonAsync<ApiResponse<bool>>(
            $"api/auth/reset-password/validate?token={Uri.EscapeDataString(token)}");
        return wrapper?.Data == true;
    }

    public async Task ResetPasswordAsync(ResetPasswordRequestDto request)
    {
        var response = await _httpClient.PostAsJsonAsync("api/auth/reset-password", request);
        if (!response.IsSuccessStatusCode)
        {
            throw new Exception(await ReadErrorAsync(response));
        }
    }

    public async Task ChangeFirstLoginPasswordAsync(FirstLoginPasswordDto request)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/auth/first-login/change-password")
        {
            Content = JsonContent.Create(request),
        };

        var response = await _httpClient.SendAsync(message);
        if (!response.IsSuccessStatusCode)
        {
            throw new Exception(await ReadErrorAsync(response));
        }
    }

    public async Task ChangePasswordAsync(ChangePasswordDto request)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "api/auth/change-password")
        {
            Content = JsonContent.Create(request),
        };
        await AttachTokenAsync(message);

        var response = await _httpClient.SendAsync(message);
        if (!response.IsSuccessStatusCode)
        {
            throw new Exception(await ReadErrorAsync(response));
        }
    }

    public async Task<SessionTimeResponseDto?> GetSessionTimeRemainingAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/auth/session-time");
        await AttachTokenAsync(request);

        var response = await _httpClient.SendAsync(request);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadFromJsonAsync<SessionTimeResponseDto>();
    }

    public async Task LogClientErrorAsync(string source, Exception exception, string? userId = null)
    {
        try
        {
            await _httpClient.PostAsJsonAsync("api/client-error", new ClientErrorLogDto
            {
                Source = source,
                Message = exception.Message,
                StackTrace = exception.ToString(),
                UserId = userId,
                Platform = OperatingSystem.IsBrowser() ? "Web" : "MAUI",
            });
        }
        catch
        {
            // The original error must still be shown to the user when logging is unavailable.
        }
    }

    public async Task LogoutAsync(string? refreshToken)
    {
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "api/auth/logout")
            {
                Content = JsonContent.Create(new { refreshToken }),
            };
            await AttachTokenAsync(message);
            await _httpClient.SendAsync(message);
        }
        catch
        {
            // Local logout still proceeds.
        }
        finally
        {
            await _tokenStorage.RemoveTokensAsync();
        }
    }

    private async Task AttachTokenAsync(HttpRequestMessage request)
    {
        var token = await _tokenStorage.GetAccessTokenAsync();
        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }

    private async Task AttachBrowserIdAsync(HttpRequestMessage request)
    {
        if (_browserIdStorage == null)
        {
            return;
        }

        var browserId = await _browserIdStorage.GetBrowserIdAsync();
        if (!string.IsNullOrWhiteSpace(browserId))
        {
            request.Headers.TryAddWithoutValidation(BrowserIdHeaderName, browserId);
        }
    }

    private async Task CaptureIssuedBrowserIdAsync(HttpResponseMessage response)
    {
        if (_browserIdStorage == null)
        {
            return;
        }

        if (!response.Headers.TryGetValues(BrowserIdIssuedHeaderName, out var values))
        {
            return;
        }

        var issued = values.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(issued))
        {
            await _browserIdStorage.SetBrowserIdAsync(issued);
        }
    }

    private static async Task<string> ReadBrowserAwareLoginErrorAsync(HttpResponseMessage response)
    {
        var message = await ReadMessageOrNullAsync(response);
        if (string.Equals(message, BrowserBoundToOtherAccountError, StringComparison.Ordinal))
        {
            return BrowserBoundToOtherAccountError;
        }

        return UniformLoginError;
    }

    private static async Task<string> ReadBrowserAwareTwoFactorErrorAsync(HttpResponseMessage response)
    {
        var message = await ReadMessageOrNullAsync(response);
        if (string.Equals(message, BrowserBoundToOtherAccountError, StringComparison.Ordinal))
        {
            return BrowserBoundToOtherAccountError;
        }

        return UniformTwoFactorError;
    }

    private static async Task<string?> ReadMessageOrNullAsync(HttpResponseMessage response)
    {
        try
        {
            var content = await response.Content.ReadAsStringAsync();
            if (string.IsNullOrWhiteSpace(content))
            {
                return null;
            }

            using var json = System.Text.Json.JsonDocument.Parse(content);
            if (json.RootElement.TryGetProperty("message", out var message)
                && message.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                return message.GetString();
            }
        }
        catch
        {
            // Fall back to the uniform message.
        }

        return null;
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response)
    {
        var content = await response.Content.ReadAsStringAsync();
        if (!string.IsNullOrWhiteSpace(content)
            && !content.Contains("<html", StringComparison.OrdinalIgnoreCase)
            && !content.Contains("<!doctype", StringComparison.OrdinalIgnoreCase)
            && !content.Contains("Bad Request", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var json = System.Text.Json.JsonDocument.Parse(content);
                if (json.RootElement.TryGetProperty("message", out var message)
                    && message.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    var text = message.GetString();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        return text;
                    }
                }

                if (json.RootElement.TryGetProperty("errors", out var errors)
                    && errors.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    foreach (var property in errors.EnumerateObject())
                    {
                        if (property.Value.ValueKind == System.Text.Json.JsonValueKind.Array)
                        {
                            foreach (var item in property.Value.EnumerateArray())
                            {
                                var text = item.GetString();
                                if (!string.IsNullOrWhiteSpace(text))
                                {
                                    return text;
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Fall through to a status-based message instead of exposing raw content.
            }
        }

        return response.StatusCode switch
        {
            HttpStatusCode.BadRequest => "Unable to process the request. Please check your input.",
            HttpStatusCode.Unauthorized => "Your session has expired. Please sign in again.",
            HttpStatusCode.Forbidden => "You do not have permission to perform this action.",
            HttpStatusCode.NotFound => "The requested resource was not found.",
            HttpStatusCode.TooManyRequests => "Too many attempts. Please try again later.",
            _ => "The server is temporarily unavailable. Please try again later.",
        };
    }
}
