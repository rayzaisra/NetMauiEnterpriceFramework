namespace __PROJECT__.Application.Exceptions;

public class ConcurrencyConflictException : Exception
{
    public const string DefaultMessage = "Data has been modified by another user. Please refresh and try again.";

    public ConcurrencyConflictException(string? message = null)
        : base(string.IsNullOrWhiteSpace(message) ? DefaultMessage : message)
    {
    }
}
