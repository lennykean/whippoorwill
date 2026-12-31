using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

internal sealed record PageSelection : TextTarget
{
    private readonly nint _host;

    internal PageSelection(PointerTarget field, nint host, UiaElement element, UiaTextRange range)
        : base(field)
    {
        _host = host;
        Element = element;
        Range = range;
    }

    internal UiaElement Element { get; }

    /// <summary>A completed replacement consumes the previous selection.</summary>
    internal UiaTextRange? Range { get; init; }

    internal string? ReadSelection(int maxLength)
    {
        return Range is null ? string.Empty : Element.ReadSelection(maxLength, Range);
    }

    internal bool Matches(HitTarget hit, UiaElement element, UiaTree tree)
    {
        return hit.Receiver == _host && tree.AreSame(Element, element);
    }
}
