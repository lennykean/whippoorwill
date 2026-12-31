using System;

namespace Whippoorwill.Windows.Overlay;

internal interface ICursorSessionLease : IDisposable
{
    int Slot { get; }

    string? ReadBadge();
}
