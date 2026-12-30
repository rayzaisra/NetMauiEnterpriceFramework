namespace __PROJECT__.Shared.Services;

public class PasskeyClientState
{
    public string? StepUpToken { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }

    public void Set(string token, DateTime expiresAtUtc)
    {
        StepUpToken = token;
        ExpiresAtUtc = expiresAtUtc;
    }

    public void Clear()
    {
        StepUpToken = null;
        ExpiresAtUtc = default;
    }

    public string? GetValidToken()
    {
        if (string.IsNullOrWhiteSpace(StepUpToken) || ExpiresAtUtc <= DateTime.UtcNow)
        {
            Clear();
            return null;
        }

        return StepUpToken;
    }
}
