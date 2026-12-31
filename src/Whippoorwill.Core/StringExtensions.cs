using System.Globalization;
using System.Text;

namespace Whippoorwill.Core;

internal static class StringExtensions
{
    private const int LongestSummary = 200;

    /// <summary>Produces a short clipboard preview.</summary>
    internal static string Summarize(this string text)
    {
        return text.Length <= LongestSummary
            ? text.Quote()
            : $"{text.Length} characters that start with {text[..LongestSummary].Quote()}";
    }

    /// <summary>Quotes application text as a single line to keep it distinct from tool output.</summary>
    internal static string Quote(this string text)
    {
        var quoted = new StringBuilder(text.Length + 2).Append('"');
        foreach (var character in text)
        {
            _ = character switch
            {
                '"' or '\\' => quoted.Append('\\').Append(character),
                '\n' => quoted.Append("\\n"),
                '\r' => quoted.Append("\\r"),
                '\t' => quoted.Append("\\t"),
                _ when char.IsControl(character) || character is '\u2028' or '\u2029' =>
                    quoted.Append(CultureInfo.InvariantCulture, $"\\u{(int)character:x4}"),
                _ => quoted.Append(character)
            };
        }

        return quoted.Append('"').ToString();
    }
}
