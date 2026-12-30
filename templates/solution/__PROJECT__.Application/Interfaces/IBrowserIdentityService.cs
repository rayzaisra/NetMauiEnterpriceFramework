namespace __PROJECT__.Application.Interfaces;

public interface IBrowserIdentityService
{
    string CreateSignedBrowserId();

    bool TryValidate(string? signedBrowserId, out string browserId);
}
