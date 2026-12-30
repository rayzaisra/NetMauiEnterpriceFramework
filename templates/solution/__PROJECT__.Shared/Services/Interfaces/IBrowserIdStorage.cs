namespace __PROJECT__.Shared.Services.Interfaces;

public interface IBrowserIdStorage
{
    Task<string?> GetBrowserIdAsync();
    Task SetBrowserIdAsync(string browserId);
}
