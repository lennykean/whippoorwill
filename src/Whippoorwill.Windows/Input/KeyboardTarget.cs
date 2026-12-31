using Whippoorwill.Abstractions;

namespace Whippoorwill.Windows.Input;

internal sealed record KeyboardTarget(PointerTarget Field, nint Receiver) : TextTarget(Field)
{
    internal IKeyboardFocus? Focus { get; init; }
}
