using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

internal abstract class TextClipboard
{
    internal abstract bool IsSystem { get; }

    internal string Name => IsSystem ? "system" : "private";

    internal string Read()
    {
        var text = Load();
        if (string.IsNullOrEmpty(text))
        {
            throw new ToolException(ToolErrors.ClipboardEmpty);
        }

        return ClipboardText.IsValid(text) ? text : throw new ToolException(ToolErrors.InvalidText);
    }

    internal void Write(string text)
    {
        if (!ClipboardText.IsValid(text))
        {
            throw new ToolException(ToolErrors.InvalidText);
        }

        Save(text);
    }

    protected abstract string? Load();

    protected abstract void Save(string text);
}
