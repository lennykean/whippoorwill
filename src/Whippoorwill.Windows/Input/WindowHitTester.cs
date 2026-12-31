using System.Linq;
using System.Threading;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

internal sealed class WindowHitTester(IWin32Platform win32, UiaTree tree)
{
    internal HitTarget FindReceiver(PointerTarget target)
    {
        var window = target.Window;
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        var screen = win32.GetClientOrigin(window.Handle) is { } origin
            ? new PixelPoint(origin.X + target.Point.X, origin.Y + target.Point.Y)
            : throw new ToolException(ToolErrors.WindowUnavailable);

        EnsureNothingOpensOver(window, screen);

        // Restrict hit testing to the target even when another app covers it.
        var receiver = window.Handle;
        PixelPoint local;
        while (true)
        {
            local = win32.ScreenToClient(receiver, screen) ?? throw new ToolException(ToolErrors.WindowUnavailable);
            if (!IsInside(receiver, screen))
            {
                throw new ToolException(ToolErrors.InvalidReceiver);
            }

            var child = win32.FindChildAt(receiver, screen);
            if (child == 0)
            {
                break;
            }

            receiver = child;
        }

        if (win32.GetWindowProcessId(receiver) != window.ProcessId ||
            !win32.IsWindowEnabled(receiver) ||
            local.X > short.MaxValue ||
            local.Y > short.MaxValue)
        {
            throw new ToolException(ToolErrors.InvalidReceiver);
        }

        var className = win32.GetClassName(receiver);
        return TargetClassifier.IgnoresMessages(className)
            ? throw new ToolException(ToolErrors.UnsupportedAction, "This kind of window only takes real input.")
            : new HitTarget(receiver, local, screen, className);
    }

    /// <summary>Rejects known buttons and returns the browser editor at the point when available.</summary>
    internal UiaElement? EnsureTextTarget(PointerTarget target, HitTarget hit, CancellationToken cancellationToken)
    {
        if (TargetClassifier.IsNativeButton(hit.ClassName) || TargetClassifier.IsActionRole(target.Role))
        {
            throw new ToolException(ToolErrors.UnsupportedInput, "This control cannot receive text.");
        }

        if (!TargetClassifier.IsChromium(target.Window.ClassName, hit.ClassName))
        {
            return null;
        }

        // Chromium can return only the document while building its accessibility tree.
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (attempt > 0)
            {
                cancellationToken.WaitHandle.WaitOne(50);
            }

            cancellationToken.ThrowIfCancellationRequested();
            var top = tree.FindAt(target.Window.Handle, hit.ScreenPoint);
            if (top?.GetBounds(target.Window)?.Contains(target.Point) == true)
            {
                var path = tree.FindPathToWindow(top).Take(32).ToArray();
                if (path.Any(control => TargetClassifier.IsActionRole(control.Role)))
                {
                    throw new ToolException(ToolErrors.UnsupportedInput, "An action control covers this point.");
                }

                if (path.FirstOrDefault(TargetClassifier.IsEditor) is { } editor)
                {
                    if (!editor.IsEnabled)
                    {
                        throw new ToolException(ToolErrors.UnsupportedInput, "The field is disabled.");
                    }

                    return editor;
                }
            }

            // Labels can forward clicks to hidden inputs. A date field's center can fall on a separator.
            if (target.Locator is UiaControlLocator locator &&
                (locator.Element.Role == "Text" || (top is not null && locator.MatchesDate(top, target.Window))))
            {
                return null;
            }
        }

        throw new ToolException(ToolErrors.UnsupportedInput, "The browser could not identify a field at this point.");
    }

    /// <summary>Rechecks the receiver, including child windows and owned popups that may now cover it.</summary>
    internal void EnsureStillThere(PointerTarget target, HitTarget hit, CancellationToken cancellationToken)
    {
        EnsureUnchanged(target.Window, hit);
        if (!target.IsStillThere() || FindReceiver(target) != hit)
        {
            throw new ToolException(ToolErrors.WindowChanged, "The element moved or went away.");
        }

        // The locator and hit test can block while the user switches windows.
        win32.EnsureInputAllowed(target.Window, cancellationToken);
    }

    internal void EnsureUnchanged(WindowInfo window, HitTarget hit)
    {
        if (!IsUnchanged(window, hit))
        {
            throw win32.IsWindowVisible(window.Handle) && !win32.IsWindowEnabled(window.Handle)
                ? new ToolException(ToolErrors.WindowUnavailable, "A dialog is blocking the window.")
                : new ToolException(
                    ToolErrors.WindowChanged,
                    "The window moved, changed its size, was closed or came to the front.");
        }
    }

    internal bool IsCovered(HitTarget hit)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        return win32.WindowFromPoint(hit.ScreenPoint) != hit.Receiver;
    }

    /// <summary>Rejects covered Chromium wheel targets that could lose or redirect the scroll.</summary>
    internal void EnsureWheelArrives(WindowInfo window, HitTarget hit)
    {
        if (!TargetClassifier.IsChromium(window.ClassName, hit.ClassName))
        {
            return;
        }

        using var dpi = win32.EnterPerMonitorDpiAwareness();
        var visible = win32.WindowFromPoint(hit.ScreenPoint);
        if (visible == 0 || win32.GetRootAncestor(visible) != window.Handle)
        {
            throw new ToolException(ToolErrors.ScrollPointObscured);
        }
    }

    /// <summary>Rejects hits beneath an owned popup even when the owner lists its menu items.</summary>
    private void EnsureNothingOpensOver(WindowInfo window, PixelPoint screen)
    {
        var popup = win32.EnumerateTopLevelWindows().FirstOrDefault(handle =>
            win32.GetOwnerWindow(handle) == window.Handle &&
            win32.GetWindowText(handle).Length == 0 &&
            win32.GetClassName(handle) != Win32LayeredOverlay.WindowClassName &&
            win32.TakesClickAt(handle, screen));
        if (popup != 0 && win32.GetClientOrigin(popup) is { } origin)
        {
            throw new ToolException(
                ToolErrors.Covered,
                $"An open menu or list covers this place. It is a window of its own: use window {popup} at " +
                $"{screen.X - origin.X},{screen.Y - origin.Y}.");
        }
    }

    private bool IsInside(nint control, PixelPoint screen)
    {
        return win32.GetClientOrigin(control) is { } origin && win32.GetClientArea(control) is { } area &&
            (area with { X = origin.X, Y = origin.Y }).Contains(screen);
    }

    private bool IsUnchanged(WindowInfo window, HitTarget hit)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        return win32.GetWindowProcessId(hit.Receiver) == window.ProcessId &&
            win32.IsWindowVisible(hit.Receiver) &&
            win32.IsWindowEnabled(hit.Receiver) &&
            win32.IsWindowEnabled(window.Handle) &&
            !win32.IsWindowCloaked(window.Handle) &&
            !win32.IsWindowMinimized(window.Handle) &&
            win32.GetRootAncestor(hit.Receiver) == window.Handle &&
            win32.GetClientArea(window.Handle) == new PixelRect(0, 0, window.Width, window.Height) &&
            win32.ScreenToClient(hit.Receiver, hit.ScreenPoint) == hit.LocalPoint &&
            IsInside(hit.Receiver, hit.ScreenPoint) &&
            (window.Foreground || !win32.IsInFront(window.Handle));
    }
}
