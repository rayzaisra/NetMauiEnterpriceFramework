namespace __PROJECT__.Application.Interfaces;

public interface IBrowserIdentityContext
{
    string? BrowserId { get; }

    bool HasBrowserToken { get; }

    string? IssuedBrowserToken { get; }

    string EnsureBrowserId();
}
