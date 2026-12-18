namespace SmartSofto.Commerce.Shared;

public static class IndianMobile
{
    public const string DeliveryError = "Enter a valid Indian delivery mobile number.";

    public static string? Normalize(string? value)
    {
        if (value is null or { Length: > 32 }) return null;
        var digits = string.Concat(value.Where(c => !char.IsWhiteSpace(c) && c is not ('(' or ')' or '-')));
        if (digits.StartsWith("+91", StringComparison.Ordinal)) digits = digits[3..];
        else if (digits.Length == 12 && digits.StartsWith("91", StringComparison.Ordinal)) digits = digits[2..];
        else if (digits.Length == 11 && digits[0] == '0') digits = digits[1..];
        return digits.Length == 10 && digits[0] is >= '6' and <= '9' && digits.All(c => c is >= '0' and <= '9')
            ? "+91" + digits : null;
    }

    public static string? DeliveryDigits(string? value) => Normalize(value)?[3..];

    public static string? ValidateDelivery(string? value) => string.IsNullOrWhiteSpace(value) ? null
        : DeliveryDigits(value) ?? throw new ArgumentException(DeliveryError);
}
