namespace __PROJECT__.Application.Exceptions;

public class RateLimitExceededException : Exception
{
    public RateLimitExceededException(string message, int retryAfterSeconds)
        : base(message)
    {
        RetryAfterSeconds = Math.Max(1, retryAfterSeconds);
    }

    public string PublicMessage => Message;

    public int RetryAfterSeconds { get; }
}
