using System.Text.RegularExpressions;

namespace JuiceBar.Api;

public static partial class Phone
{
    /// <summary>
    /// One form per number, so that a customer has one punch card: spaces, dashes and brackets go, and an
    /// Israeli number with its country code becomes the local one (+972 50-555-0142 is 0505550142).
    /// Returns null unless 9 to 15 digits remain.
    /// </summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var digits = Separators().Replace(raw.Trim(), "");
        if (digits.StartsWith('+')) digits = digits[1..];
        else if (digits.StartsWith("00")) digits = digits[2..];
        // Local numbers start with 0, so a leading 972 is always the country code. Some people keep the 0 after it.
        if (digits.StartsWith("972")) digits = "0" + digits[3..].TrimStart('0');
        return Digits().IsMatch(digits) ? digits : null;
    }

    [GeneratedRegex(@"[\s\-()]")]
    private static partial Regex Separators();

    [GeneratedRegex(@"^\d{9,15}$")]
    private static partial Regex Digits();
}
