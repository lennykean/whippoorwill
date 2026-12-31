using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows;

internal sealed class WindowController(IWin32Platform win32, ITraceSink trace) : IWindowController
{
    public void Apply(WindowInfo window, WindowControlRequest request)
    {
        // A busy owner can block synchronous show and resize calls.
        if (!win32.IsWindowAnswering(window.Handle))
        {
            throw new ToolException(ToolErrors.WindowUnresponsive);
        }

        if (request.HasBounds &&
            request.State != WindowStateAction.Restore &&
            win32.IsWindowMinimized(window.Handle))
        {
            throw new ToolException(
                ToolErrors.WindowUnavailable, "The window is minimized. Restore it to give it new bounds.");
        }

        using var dpi = win32.EnterPerMonitorDpiAwareness();
        if (!ApplyRequestedChange(window.Handle, request))
        {
            throw new ToolException(ToolErrors.WindowControlFailed);
        }
    }

    public PixelRect? GetOuterBounds(WindowInfo window)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        return win32.GetWindowBounds(window.Handle);
    }

    private bool ApplyRequestedChange(nint handle, WindowControlRequest request)
    {
        if (request.State == WindowStateAction.Close)
        {
            trace.Write("window-control", handle, "close");
            return win32.PostClose(handle);
        }

        if (request.State == WindowStateAction.Minimize)
        {
            trace.Write("window-control", handle, "minimize");
            win32.ShowWindowNoActivate(handle, minimize: true);
            return win32.IsWindowMinimized(handle);
        }

        if (request.State == WindowStateAction.Restore &&
            (win32.IsWindowMinimized(handle) || win32.IsWindowMaximized(handle)))
        {
            trace.Write("window-control", handle, "restore");
            win32.ShowWindowNoActivate(handle, minimize: false);
            if (win32.IsWindowMinimized(handle))
            {
                return false;
            }
        }

        if (request.HasBounds)
        {
            if (win32.IsWindowMaximized(handle))
            {
                win32.ShowWindowNoActivate(handle, minimize: false);
            }

            trace.Write("window-control", handle, "set_bounds");
            return win32.SetWindowBoundsNoActivate(
                handle,
                request.Left,
                request.Top,
                request.Width,
                request.Height,
                sendToBack: request.State == WindowStateAction.SendToBack);
        }

        if (request.State == WindowStateAction.SendToBack)
        {
            trace.Write("window-control", handle, "send_to_back");
            return win32.SetWindowBoundsNoActivate(handle, null, null, null, null, sendToBack: true);
        }

        return true;
    }
}
