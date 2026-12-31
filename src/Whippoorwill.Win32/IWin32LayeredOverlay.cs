using System;
using System.Threading;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Win32;

internal interface IWin32LayeredOverlay : IDisposable
{
    /// <summary>Gets the premultiplied BGRA pixels that <see cref="Present"/> shows.</summary>
    nint Pixels { get; }

    /// <summary>Presents the source region with its top-left corner at the specified screen pixel.</summary>
    bool Present(PixelRect part, PixelPoint place, byte opacity);

    bool BringToFront();

    /// <summary>Pumps window messages until the next eligible refresh or an explicit wake signal.</summary>
    void Wait(EventWaitHandle wake, int milliseconds);
}
