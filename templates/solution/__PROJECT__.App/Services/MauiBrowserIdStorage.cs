using Microsoft.Maui.Storage;

using __PROJECT__.Shared.Services.Interfaces;

namespace __PROJECT__.App.Services;

public class MauiBrowserIdStorage : IBrowserIdStorage
{
    private const string BrowserIdKey = "pc_browser_id";

    public Task<string?> GetBrowserIdAsync()
        => SecureStorage.Default.GetAsync(BrowserIdKey);

    public Task SetBrowserIdAsync(string browserId)
        => SecureStorage.Default.SetAsync(BrowserIdKey, browserId);
}
