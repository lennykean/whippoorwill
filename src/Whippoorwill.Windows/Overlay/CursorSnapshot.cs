using Whippoorwill.Abstractions;

namespace Whippoorwill.Windows.Overlay;

internal readonly record struct CursorSnapshot(int X, int Y, int Direction = 1)
{
    internal PixelPoint Position => new(X, Y);

    internal int NormalizedDirection => Direction < 0 ? -1 : 1;
}
