using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows.Input;

namespace Whippoorwill.Windows;

internal sealed class WindowCatalog(IWin32Platform win32, TimeProvider time, ITraceSink trace) : IWindowCatalog
{
    private static readonly string[] ShellClasses = ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd"];
    private static readonly TimeSpan WatchDuration = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan WatchInterval = TimeSpan.FromMilliseconds(10);

    public IReadOnlyList<WindowInfo> Enumerate()
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        nint[] foreground = [.. win32.EnumerateForeground()];
        return
        [
            .. win32.EnumerateTopLevelWindows().Select(handle => TryDescribe(handle, foreground)).OfType<WindowInfo>()
                .Where(window => window.Title.Length > 0 || !ShellClasses.Contains(window.ClassName))
        ];
    }

    public WindowInfo? Find(nint handle)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        return handle != 0 && win32.GetRootAncestor(handle) == handle
            ? TryDescribe(handle, [.. win32.EnumerateForeground()])
            : null;
    }

    public bool IsHung(nint handle)
    {
        return win32.IsWindowHung(handle);
    }

    public bool IsAnswering(nint handle)
    {
        return win32.IsWindowAnswering(handle);
    }

    public bool MayHaveStaleFrame(WindowInfo window)
    {
        if (!TargetClassifier.IsChromiumClass(window.ClassName))
        {
            return false;
        }

        using var dpi = win32.EnterPerMonitorDpiAwareness();
        var covers = win32.EnumerateTopLevelWindows()
            .TakeWhile(handle => handle != window.Handle)
            .Where(handle => win32.GetOwnerWindow(handle) != window.Handle &&
                win32.GetClassName(handle) != Win32LayeredOverlay.WindowClassName &&
                win32.IsOpaque(handle))
            .Select(win32.GetWindowBounds)
            .OfType<PixelRect>();
        return covers.Cover(new PixelRect(window.Left, window.Top, window.Width, window.Height));
    }

    public bool IsEnabled(nint handle)
    {
        return win32.IsWindowEnabled(handle);
    }

    public async ValueTask<bool> ComesToFrontAsync(WindowInfo window, CancellationToken cancellationToken)
    {
        if (window.Foreground)
        {
            return false;
        }

        var started = time.GetTimestamp();
        while (!win32.IsInFront(window.Handle) && time.GetElapsedTime(started) < WatchDuration &&
            !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(WatchInterval, time, CancellationToken.None).ConfigureAwait(false);
        }

        var cameToFront = win32.IsInFront(window.Handle);
        trace.Write("settled", window.Handle, cameToFront ? "activation-observed" : "no-activation-observed");
        return cameToFront;
    }

    private static WindowKind Classify(string className, string title, nint owner)
    {
        return className switch
        {
            "#32768" or "ComboLBox" or "DropDown" => WindowKind.Menu,
            "tooltips_class32" => WindowKind.Tooltip,
            "#32770" => WindowKind.Dialog,
            _ when title.Length == 0 => WindowKind.Popup,
            _ => owner != 0 ? WindowKind.Dialog : WindowKind.Window
        };
    }

    private static string? TryGetProcessName(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    private WindowInfo? TryDescribe(nint handle, nint[] foreground)
    {
        var className = win32.GetClassName(handle);
        if (className == Win32LayeredOverlay.WindowClassName ||
            !win32.IsWindowVisible(handle) ||
            win32.IsWindowCloaked(handle) ||
            win32.GetClientArea(handle) is not { } area ||
            win32.GetClientOrigin(handle) is not { } origin)
        {
            return null;
        }

        var title = win32.GetWindowText(handle);
        var minimized = win32.IsWindowMinimized(handle);
        var processId = win32.GetWindowProcessId(handle);
        if (processId == 0 || (title.Length == 0 && (minimized || area.Width <= 0 || area.Height <= 0)))
        {
            return null;
        }

        var owner = win32.GetOwnerWindow(handle);
        return new WindowInfo(
            handle,
            TryGetProcessName(processId),
            title,
            Classify(className, title, owner),
            owner,
            processId,
            className,
            minimized,
            foreground.Contains(handle),
            origin.X,
            origin.Y,
            area.Width,
            area.Height);
    }
}
