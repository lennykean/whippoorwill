namespace Whippoorwill.Abstractions;

/// <summary>Top-level window and its client area in physical pixels.</summary>
/// <param name="Handle">Native handle used as the tool's window ID.</param>
/// <param name="App">Owning process name without <c>.exe</c>, if available.</param>
/// <param name="Title">Window title, usually empty for menus and popups.</param>
/// <param name="Kind">Window category, such as dialog or menu.</param>
/// <param name="Owner">Owner handle, or zero for unowned windows.</param>
/// <param name="ProcessId">Owning process ID.</param>
/// <param name="ClassName">Win32 window class.</param>
/// <param name="Minimized">Whether the window is minimized.</param>
/// <param name="Foreground">Whether the window or an owned dialog is in front.</param>
/// <param name="Left">Client area's left edge in screen coordinates.</param>
/// <param name="Top">Client area's top edge in screen coordinates.</param>
/// <param name="Width">Client width in pixels.</param>
/// <param name="Height">Client height in pixels.</param>
public sealed record WindowInfo(
    nint Handle,
    string? App,
    string Title,
    WindowKind Kind,
    nint Owner,
    int ProcessId,
    string ClassName,
    bool Minimized,
    bool Foreground,
    int Left,
    int Top,
    int Width,
    int Height)
{
    /// <summary>Client bounds relative to the upper-left client pixel.</summary>
    public PixelRect Area => new(0, 0, Width, Height);
}
