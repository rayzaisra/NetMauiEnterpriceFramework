using System.Net.Http.Json;

using Microsoft.JSInterop;

using __PROJECT__.Application.DTOs.General;
using __PROJECT__.Application.DTOs.Auth;

namespace __PROJECT__.Shared.Services;

public class PasskeyApiService
{
    private readonly HttpClient _httpClient;
    private readonly IJSRuntime _js;
    private readonly PasskeyClientState _state;

    public PasskeyApiService(HttpClient httpClient, IJSRuntime js, PasskeyClientState state)
    {
        _httpClient = httpClient;
        _js = js;
        _state = state;
    }

    public async Task<bool> IsSupportedAsync()
        => await _js.InvokeAsync<bool>("ryzcorePasskey.isSupported");

    public async Task<List<PasskeyCredentialDto>> ListAsync(string? userId = null)
    {
        var url = string.IsNullOrWhiteSpace(userId) ? "api/passkey/credentials" : $"api/passkey/credentials?userId={Uri.EscapeDataString(userId)}";
        var wrapper = await _httpClient.GetFromJsonAsync<ApiResponse<List<PasskeyCredentialDto>>>(url);
        return wrapper?.Data ?? new();
    }

    public async Task RegisterAsync(string? friendlyName = null)
    {
        var options = await _httpClient.PostAsync("api/passkey/register/options", null);
        options.EnsureSuccessStatusCode();
        var wrapper = await options.Content.ReadFromJsonAsync<ApiResponse<PasskeyRegisterOptionsResponseDto>>();
        var opt = wrapper?.Data ?? throw new InvalidOperationException("No passkey options.");
        var attestationJson = await _js.InvokeAsync<string>("ryzcorePasskey.create", opt.OptionsJson);
        var complete = await _httpClient.PostAsJsonAsync("api/passkey/register/complete", new PasskeyRegisterCompleteRequestDto
        {
            ChallengeId = opt.ChallengeId,
            AttestationJson = attestationJson,
            FriendlyName = friendlyName,
        });
        complete.EnsureSuccessStatusCode();
    }

    public async Task RevokeAsync(long id, string? reason = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Delete, $"api/passkey/credentials/{id}")
        {
            Content = JsonContent.Create(new PasskeyRevokeRequestDto { Reason = reason })
        };
        var res = await _httpClient.SendAsync(req);
        res.EnsureSuccessStatusCode();
    }

    public async Task<bool> StepUpAsync(string purpose = "admin_critical")
    {
        var options = await _httpClient.PostAsJsonAsync("api/passkey/step-up/options", new PasskeyStepUpOptionsRequestDto { Purpose = purpose });
        options.EnsureSuccessStatusCode();
        var wrapper = await options.Content.ReadFromJsonAsync<ApiResponse<PasskeyStepUpOptionsResponseDto>>();
        var opt = wrapper?.Data ?? throw new InvalidOperationException("No step-up options.");
        var assertionJson = await _js.InvokeAsync<string>("ryzcorePasskey.get", opt.OptionsJson);
        var complete = await _httpClient.PostAsJsonAsync("api/passkey/step-up/complete", new PasskeyStepUpCompleteRequestDto
        {
            ChallengeId = opt.ChallengeId,
            AssertionJson = assertionJson,
        });
        complete.EnsureSuccessStatusCode();
        var resultWrapper = await complete.Content.ReadFromJsonAsync<ApiResponse<PasskeyStepUpCompleteResponseDto>>();
        var result = resultWrapper?.Data ?? throw new InvalidOperationException("No step-up result.");
        _state.Set(result.StepUpToken, result.ExpiresAtUtc);
        return true;
    }
}
