using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows.Input;

namespace Whippoorwill.Windows;

internal static class Win32PlatformExtensions
{
    private const int MaxOwners = 32;

    /// <summary>Enumerates the foreground window and its owners, including the parent of a modal dialog.</summary>
    internal static IEnumerable<nint> EnumerateForeground(this IWin32Platform win32)
    {
        var handle = win32.GetForegroundWindow();
        handle = handle == 0 ? 0 : win32.GetRootAncestor(handle);
        for (var depth = 0; handle != 0 && depth < MaxOwners; depth++)
        {
            yield return handle;
            handle = win32.GetOwnerWindow(handle);
        }
    }

    /// <summary>Checks whether posting to Chromium could redirect input to a sibling window.</summary>
    internal static bool HasBrowserConflict(this IWin32Platform win32, WindowInfo window, string receiverClass)
    {
        if (!TargetClassifier.IsChromium(window.ClassName, receiverClass))
        {
            return false;
        }

        var front = win32.GetForegroundWindow();
        return front != 0 && front != window.Handle && win32.GetWindowProcessId(front) == window.ProcessId;
    }

    internal static void EnsureNoBrowserConflict(this IWin32Platform win32, WindowInfo window, string receiverClass)
    {
        if (win32.HasBrowserConflict(window, receiverClass))
        {
            throw new ToolException(
                ToolErrors.WindowUnavailable,
                "Another window of this app is in front. Wait until the user switches apps to avoid taking focus.");
        }
    }

    internal static bool IsKeyboardReceiver(this IWin32Platform win32, WindowInfo window, nint receiver)
    {
        return win32.GetWindowProcessId(receiver) == window.ProcessId &&
            win32.IsWindowEnabled(window.Handle) &&
            !win32.IsWindowMinimized(window.Handle) &&
            win32.IsWindowEnabled(receiver) &&
            win32.IsWindowVisible(receiver) &&
            (receiver == window.Handle || win32.IsChildWindow(window.Handle, receiver));
    }

    internal static void EnsureInputAllowed(
        this IWin32Platform win32,
        WindowInfo window,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!window.Foreground && win32.IsInFront(window.Handle))
        {
            throw new ToolException(ToolErrors.WindowChanged, "The window came to the front.");
        }
    }

    internal static bool IsInFront(this IWin32Platform win32, nint window)
    {
        return win32.EnumerateForeground().Contains(window);
    }
}
