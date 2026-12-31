namespace Whippoorwill.Abstractions;

/// <summary>Captures a window's client-area image without requiring the window to be foreground.</summary>
public interface IScreenCapture
{
    /// <summary>Requests a repaint before an inspection that does not capture pixels.</summary>
    void RequestFrame(WindowInfo window);

    /// <summary>Captures the client area in physical pixels, returning null if capture is unavailable.</summary>
    WindowImage? CaptureClientArea(WindowInfo window);
}
