using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Whippoorwill.Abstractions;

/// <summary>Reports window state on the current desktop.</summary>
public interface IWindowCatalog
{
    /// <summary>Lists visible windows, dialogs, menus and popups from front to back.</summary>
    IReadOnlyList<WindowInfo> Enumerate();

    /// <summary>Looks up a native handle. Returns null if the window is gone or hidden.</summary>
    WindowInfo? Find(nint handle);

    /// <summary>Confirms a window reported as hung still fails to answer.</summary>
    bool IsHung(nint handle);

    /// <summary>Waits up to one second for a response from the window.</summary>
    bool IsAnswering(nint handle);

    /// <summary>Estimates whether occlusion may have caused a window to stop repainting.</summary>
    bool MayHaveStaleFrame(WindowInfo window);

    /// <summary>Checks whether the window can receive input. A modal dialog can disable its owner.</summary>
    bool IsEnabled(nint handle);

    /// <summary>Checks whether a background window or one of its dialogs came forward after input.</summary>
    /// <remarks>Cancellation ends the observation early. The input has already been sent.</remarks>
    ValueTask<bool> ComesToFrontAsync(WindowInfo window, CancellationToken cancellationToken);
}
