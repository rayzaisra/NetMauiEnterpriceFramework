using System.ComponentModel.DataAnnotations;

namespace __PROJECT__.Application.Common;

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class OptionalEmailAddressAttribute : ValidationAttribute
{
    private static readonly EmailAddressAttribute Inner = new();

    public OptionalEmailAddressAttribute()
        : base("The {0} field is not a valid e-mail address.")
    {
    }

    public override bool IsValid(object? value)
    {
        if (value is not string text || string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var trimmed = text.Trim();
        return trimmed.Length <= 254 && Inner.IsValid(trimmed);
    }
}
