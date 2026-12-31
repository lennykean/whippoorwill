using System.Linq;

namespace Whippoorwill.Abstractions;

/// <summary>Text supported by the shared and private clipboard tools.</summary>
public static class ClipboardText
{
    /// <summary>Maximum number of UTF-16 code units in one clipboard operation.</summary>
    public const int MaxLength = 65536;

    /// <summary>Checks length and rejects control characters other than tabs and line breaks.</summary>
    public static bool IsValid(string text)
    {
        return text is { Length: > 0 and <= MaxLength } &&
            !text.Any(ch => char.IsControl(ch) && ch is not ('\r' or '\n' or '\t'));
    }
}
