namespace __PROJECT__.Application.Exceptions;

public class PasskeyValidationException : Exception
{
    public PasskeyValidationException(string message)
        : base(message)
    {
        PublicMessage = message;
    }

    public string PublicMessage { get; }
}
