using System.Text.RegularExpressions;

namespace JuiceBar.Api;

public static partial class Phone
{
    /// <summary>Strips spaces, dashes and brackets. Returns null unless 9 to 15 digits remain.</summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var digits = Separators().Replace(raw.Trim(), "");
        if (digits.StartsWith('+')) digits = digits[1..];
        return Digits().IsMatch(digits) ? digits : null;
    }

    [GeneratedRegex(@"[\s\-()]")]
    private static partial Regex Separators();

    [GeneratedRegex(@"^\d{9,15}$")]
    private static partial Regex Digits();
}
