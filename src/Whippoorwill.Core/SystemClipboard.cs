using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

internal sealed class SystemClipboard(ISystemClipboard clipboard) : TextClipboard
{
    internal override bool IsSystem => true;

    protected override string? Load()
    {
        return clipboard.ReadText();
    }

    protected override void Save(string text)
    {
        clipboard.WriteText(text);
    }
}
