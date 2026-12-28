using System.Globalization;

namespace CodeMergeTool.Models;

/// <summary>
/// Rough token counts from character counts. Tokenizers differ: code runs at 3 to 4 characters a token,
/// and accented text is denser.
/// </summary>
public static class TokenEstimate
{
    public static long From(long characters, long nonAscii) =>
        (long)Math.Ceiling((characters - nonAscii) / 3.5 + nonAscii / 1.5);

    /// <summary>Short form for narrow places, such as 850, 1.2K, 48K or 1.3M.</summary>
    public static string Shorten(long tokens) => tokens switch
    {
        < 1000 => tokens.ToString(CultureInfo.CurrentCulture),
        < 9_950 => $"{tokens / 1000d:0.0}K",
        < 999_500 => $"{tokens / 1000d:0}K",
        _ => $"{tokens / 1_000_000d:0.0}M"
    };
}
