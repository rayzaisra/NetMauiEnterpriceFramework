using __PROJECT__.Shared.Services.Interfaces;

namespace __PROJECT__.Shared.Services;

public class BrowserIdStorage : IBrowserIdStorage
{
    // Web uses an HttpOnly cookie managed by the server/browser.
    public Task<string?> GetBrowserIdAsync() => Task.FromResult<string?>(null);
    public Task SetBrowserIdAsync(string browserId) => Task.CompletedTask;
}
