using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.CompilerServices;

using Whippoorwill.Abstractions;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.System.Diagnostics.ToolHelp;
using Windows.Win32.System.SystemServices;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Whippoorwill.Win32;

internal class Win32Platform : IWin32Platform
{
    private static readonly DPI_AWARENESS_CONTEXT PerMonitorAwareV2 = new(-4);

    public event Action<nint, int>? MessageSending;

    public IDisposable EnterPerMonitorDpiAwareness()
    {
        return EnterDpiAwareness(PerMonitorAwareV2);
    }

    public IReadOnlyList<nint> EnumerateTopLevelWindows()
    {
        return Win32WindowList.GetTopLevel().ConvertAll(window => (nint)window);
    }

    public bool IsWindowVisible(nint handle)
    {
        return PInvoke.IsWindowVisible(new HWND(handle));
    }

    public unsafe bool IsWindowCloaked(nint handle)
    {
        var cloaked = 0;
        var hr = PInvoke.DwmGetWindowAttribute(
            new HWND(handle),
            DWMWINDOWATTRIBUTE.DWMWA_CLOAKED,
            &cloaked,
            sizeof(int));
        return hr == 0 && cloaked != 0;
    }

    public bool IsWindowMinimized(nint handle)
    {
        return PInvoke.IsIconic(new HWND(handle));
    }

    public bool IsWindowMaximized(nint handle)
    {
        return PInvoke.IsZoomed(new HWND(handle));
    }

    public bool IsWindowEnabled(nint handle)
    {
        return PInvoke.IsWindowEnabled(new HWND(handle));
    }

    public bool IsOpaque(nint handle)
    {
        const WINDOW_EX_STYLE seeThrough = WINDOW_EX_STYLE.WS_EX_LAYERED | WINDOW_EX_STYLE.WS_EX_TRANSPARENT;
        var exStyle = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(new HWND(handle), WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        return IsWindowVisible(handle) && !IsWindowMinimized(handle) && !IsWindowCloaked(handle) &&
            (exStyle & seeThrough) == 0;
    }

    public bool IsWindowHung(nint handle)
    {
        // Windows can keep reporting a hang after the window resumes responding.
        return PInvoke.IsHungAppWindow(new HWND(handle)) && !IsWindowAnswering(handle);
    }

    public unsafe bool IsWindowAnswering(nint handle)
    {
        return PInvoke.SendMessageTimeout(
            new HWND(handle),
            PInvoke.WM_NULL,
            default,
            default,
            SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_NORMAL,
            1000,
            null) != 0;
    }

    public bool IsChildWindow(nint parent, nint child)
    {
        return PInvoke.IsChild(new HWND(parent), new HWND(child));
    }

    public unsafe int GetWindowProcessId(nint handle)
    {
        uint processId;
        _ = PInvoke.GetWindowThreadProcessId(new HWND(handle), &processId);
        return (int)processId;
    }

    public unsafe int GetParentProcessId(int processId)
    {
        using var snapshot = PInvoke.CreateToolhelp32Snapshot_SafeHandle(
            CREATE_TOOLHELP_SNAPSHOT_FLAGS.TH32CS_SNAPPROCESS, 0);
        var entry = new PROCESSENTRY32W { dwSize = (uint)sizeof(PROCESSENTRY32W) };
        for (var found = PInvoke.Process32FirstW(snapshot, ref entry);
            found;
            found = PInvoke.Process32NextW(snapshot, ref entry))
        {
            if (entry.th32ProcessID == (uint)processId)
            {
                return (int)entry.th32ParentProcessID;
            }
        }

        return 0;
    }

    public unsafe string GetWindowText(nint handle)
    {
        const int capacity = 1024;
        var buffer = stackalloc char[capacity];
        var length = PInvoke.GetWindowText(new HWND(handle), buffer, capacity);
        return new string(buffer, 0, length);
    }

    public unsafe string GetClassName(nint handle)
    {
        const int capacity = 1024;
        var buffer = stackalloc char[capacity];
        var length = PInvoke.GetClassName(new HWND(handle), buffer, capacity);
        return new string(buffer, 0, length);
    }

    public PixelRect? GetClientArea(nint handle)
    {
        return PInvoke.GetClientRect(new HWND(handle), out var area) ? ToPixelRect(area) : null;
    }

    public PixelRect? GetWindowBounds(nint handle)
    {
        return PInvoke.GetWindowRect(new HWND(handle), out var bounds) ? ToPixelRect(bounds) : null;
    }

    public void ShowWindowNoActivate(nint handle, bool minimize)
    {
        var cmd = minimize ? SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE : SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE;
        _ = PInvoke.ShowWindow(new HWND(handle), cmd);
    }

    public bool SetWindowBoundsNoActivate(
        nint handle,
        int? left,
        int? top,
        int? width,
        int? height,
        bool sendToBack = false)
    {
        var moving = left is not null || top is not null;
        var sizing = width is not null || height is not null;
        if (GetWindowBounds(handle) is not { } current)
        {
            return false;
        }

        var flags = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;
        if (!sendToBack)
        {
            flags |= SET_WINDOW_POS_FLAGS.SWP_NOZORDER;
        }

        if (!moving)
        {
            flags |= SET_WINDOW_POS_FLAGS.SWP_NOMOVE;
        }

        if (!sizing)
        {
            flags |= SET_WINDOW_POS_FLAGS.SWP_NOSIZE;
        }

        var insertAfter = sendToBack ? new HWND(1) : default;
        return PInvoke.SetWindowPos(
            new HWND(handle),
            insertAfter,
            left ?? current.X,
            top ?? current.Y,
            width ?? current.Width,
            height ?? current.Height,
            flags);
    }

    public PixelPoint? GetClientOrigin(nint handle)
    {
        return GetClientArea(handle) is { } area &&
            ClientToScreen(handle, default) is { } start &&
            ClientToScreen(handle, new PixelPoint(area.Width, 0)) is { } end
                ? new PixelPoint(Math.Min(start.X, end.X), start.Y)
                : null;
    }

    public PixelPoint? ScreenToClient(nint handle, PixelPoint screenPoint)
    {
        // Match the window's DPI context before converting logical coordinates.
        var window = new HWND(handle);
        var logical = ToUnitsOf(window, screenPoint);
        var point = new Point(logical.X, logical.Y);
        using var dpi = EnterDpiAwarenessOf(window);
        return PInvoke.ScreenToClient(window, ref point) ? new PixelPoint(point.X, point.Y) : null;
    }

    public unsafe nint GetRootAncestor(nint handle)
    {
        return (nint)PInvoke.GetAncestor(new HWND(handle), GET_ANCESTOR_FLAGS.GA_ROOT).Value;
    }

    public unsafe nint GetOwnerWindow(nint handle)
    {
        return (nint)PInvoke.GetWindow(new HWND(handle), GET_WINDOW_CMD.GW_OWNER).Value;
    }

    public virtual unsafe nint GetForegroundWindow()
    {
        return (nint)PInvoke.GetForegroundWindow().Value;
    }

    public unsafe nint GetFocusedWindow(nint handle)
    {
        var info = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
        return PInvoke.GetGUIThreadInfo(PInvoke.GetWindowThreadProcessId(new HWND(handle), null), ref info)
            ? (nint)info.hwndFocus.Value
            : 0;
    }

    public unsafe nint WindowFromPoint(PixelPoint screenPoint)
    {
        return (nint)PInvoke.WindowFromPoint(new Point(screenPoint.X, screenPoint.Y)).Value;
    }

    public nint FindChildAt(nint parent, PixelPoint screenPoint)
    {
        return FindChild(new HWND(parent), screenPoint);
    }

    public bool TakesClickAt(nint handle, PixelPoint screenPoint)
    {
        return TakesClickAt(new HWND(handle), screenPoint);
    }

    public bool IsEditProtectedOrReadOnly(nint editHandle)
    {
        return new Win32Edit(editHandle).IsProtected(forWrite: true);
    }

    public bool IsEditPassword(nint editHandle)
    {
        return new Win32Edit(editHandle).IsProtected(forWrite: false);
    }

    public bool IsOwnerDrawButton(nint buttonHandle)
    {
        var style = PInvoke.GetWindowLong(new HWND(buttonHandle), WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        return (style & PInvoke.BS_TYPEMASK) == PInvoke.BS_OWNERDRAW;
    }

    public bool TakesDoubleClicks(nint handle)
    {
        var style = PInvoke.GetClassLong(new HWND(handle), GET_CLASS_LONG_INDEX.GCL_STYLE);
        return (style & (uint)WNDCLASS_STYLES.CS_DBLCLKS) != 0;
    }

    public TimeSpan GetDoubleClickTime()
    {
        return TimeSpan.FromMilliseconds(PInvoke.GetDoubleClickTime());
    }

    public bool AreCloseEnoughForDoubleClick(nint handle, PixelPoint one, PixelPoint other)
    {
        // Applications round half the double-click tolerance differently.
        var dpi = PInvoke.GetDpiForWindow(new HWND(handle));
        return Math.Abs(one.X - other.X) <= PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CXDOUBLECLK, dpi) &&
            Math.Abs(one.Y - other.Y) <= PInvoke.GetSystemMetricsForDpi(SYSTEM_METRICS_INDEX.SM_CYDOUBLECLK, dpi);
    }

    public IWin32LayeredOverlay? CreateLayeredOverlay(int width, int height)
    {
        return Win32LayeredOverlay.TryCreate(width, height);
    }

    public IDisposable RaiseTimerResolution()
    {
        return new TimerResolutionScope();
    }

    public bool PostMouseMove(
        nint handle,
        PixelPoint clientPoint,
        bool leftButtonDown = false,
        PointerModifiers modifiers = PointerModifiers.None)
    {
        var flags = (leftButtonDown ? MODIFIERKEYS_FLAGS.MK_LBUTTON : 0) | ToModifierFlags(modifiers);
        return Post(handle, PInvoke.WM_MOUSEMOVE, new WPARAM((uint)flags), PackPoint(clientPoint));
    }

    public bool PostMouseButton(
        nint handle,
        PointerButton button,
        MouseButtonEvent eventKind,
        PixelPoint clientPoint,
        PointerModifiers modifiers = PointerModifiers.None)
    {
        var (down, buttonFlag) = button switch
        {
            PointerButton.Left => (PInvoke.WM_LBUTTONDOWN, MODIFIERKEYS_FLAGS.MK_LBUTTON),
            PointerButton.Right => (PInvoke.WM_RBUTTONDOWN, MODIFIERKEYS_FLAGS.MK_RBUTTON),
            PointerButton.Middle => (PInvoke.WM_MBUTTONDOWN, MODIFIERKEYS_FLAGS.MK_MBUTTON),
            _ => throw new ArgumentOutOfRangeException(nameof(button))
        };

        // The down, up and double-click message IDs are consecutive for each button.
        var message = down + eventKind switch
        {
            MouseButtonEvent.Down => 0u,
            MouseButtonEvent.Up => 1u,
            MouseButtonEvent.DoubleClick => 2u,
            _ => throw new ArgumentOutOfRangeException(nameof(eventKind))
        };
        var flags = (eventKind == MouseButtonEvent.Up ? 0 : buttonFlag) | ToModifierFlags(modifiers);
        return Post(handle, message, new WPARAM((uint)flags), PackPoint(clientPoint));
    }

    public bool PostMouseWheel(nint handle, bool horizontal, int directionSign, PixelPoint screenPoint)
    {
        var message = horizontal ? PInvoke.WM_MOUSEHWHEEL : PInvoke.WM_MOUSEWHEEL;
        var delta = new WPARAM(unchecked((nuint)(uint)((Math.Sign(directionSign) * (int)PInvoke.WHEEL_DELTA) << 16)));
        return Post(handle, message, delta, PackPoint(ToUnitsOf(new HWND(handle), screenPoint)));
    }

    public bool PostButtonClick(nint handle)
    {
        return Post(handle, PInvoke.BM_CLICK, default, default);
    }

    public bool PostClose(nint handle)
    {
        return Post(handle, PInvoke.WM_CLOSE, default, default);
    }

    public IReadOnlyList<MenuItem> ReadMenu(nint handle)
    {
        return Win32Menu.Read(new HWND(handle));
    }

    public bool PostMenuCommand(nint handle, int command)
    {
        return Post(handle, PInvoke.WM_COMMAND, new WPARAM((nuint)(ushort)command), default);
    }

    public bool PostCharacter(nint handle, char character)
    {
        return Post(handle, PInvoke.WM_CHAR, new WPARAM(character), new LPARAM(1));
    }

    public bool PostKey(nint handle, int virtualKey, bool down)
    {
        var scan = (int)PInvoke.MapVirtualKey((uint)virtualKey, MAP_VIRTUAL_KEY_TYPE.MAPVK_VK_TO_VSC);
        var isExtended = virtualKey is >= (int)VIRTUAL_KEY.VK_PRIOR and <= (int)VIRTUAL_KEY.VK_DOWN
            or (int)VIRTUAL_KEY.VK_DELETE
            or (int)VIRTUAL_KEY.VK_INSERT;
        var flags = 1u | ((uint)scan << 16) | (isExtended ? 1u << 24 : 0u) | (down ? 0u : 0xC0000000u);
        var message = down ? PInvoke.WM_KEYDOWN : PInvoke.WM_KEYUP;
        return Post(handle, message, new WPARAM((nuint)virtualKey), new LPARAM((nint)flags));
    }

    public bool HasEditRoomFor(nint editHandle, int length, bool replacesAll)
    {
        return new Win32Edit(editHandle).HasRoomFor(length, replacesAll);
    }

    public bool TryReplaceEditSelection(nint editHandle, string text)
    {
        MessageSending?.Invoke(editHandle, (int)PInvoke.EM_REPLACESEL);
        return new Win32Edit(editHandle).TryReplaceSelection(text);
    }

    public EditSelection? ReadEditSelection(nint editHandle)
    {
        return new Win32Edit(editHandle).ReadSelection();
    }

    public bool TrySelectAllEdit(nint editHandle)
    {
        MessageSending?.Invoke(editHandle, (int)PInvoke.EM_SETSEL);
        return new Win32Edit(editHandle).TrySelectAll();
    }

    public bool PostSelectAllEdit(nint editHandle)
    {
        return Post(editHandle, PInvoke.EM_SETSEL, default, new LPARAM(-1));
    }

    public bool IsAllSelectedInEdit(nint editHandle)
    {
        return new Win32Edit(editHandle).IsAllSelected();
    }

    public bool? CanUndoEdit(nint editHandle)
    {
        return new Win32Edit(editHandle).CanUndo();
    }

    public bool TryUndoEdit(nint editHandle)
    {
        MessageSending?.Invoke(editHandle, (int)PInvoke.EM_UNDO);
        return new Win32Edit(editHandle).TryUndo();
    }

    public PixelRect GetMonitorBounds(PixelPoint screenPoint)
    {
        var monitor = PInvoke.MonitorFromPoint(
            new Point(screenPoint.X, screenPoint.Y),
            MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = (uint)Unsafe.SizeOf<MONITORINFO>() };
        if (monitor != HMONITOR.Null && PInvoke.GetMonitorInfo(monitor, ref info))
        {
            return ToPixelRect(info.rcMonitor);
        }

        return new PixelRect(0, 0, 1920, 1080);
    }

    public uint? GetLastInputTick()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Unsafe.SizeOf<LASTINPUTINFO>() };
        return PInvoke.GetLastInputInfo(ref info) ? info.dwTime : null;
    }

    public unsafe int? StartProcessNoActivate(string executablePath, IReadOnlyList<string>? arguments)
    {
        var commandLine = Win32CommandLine.Build(executablePath, arguments);
        var commandBuffer = new char[commandLine.Length + 1];
        commandLine.CopyTo(commandBuffer);
        var commandSpan = commandBuffer.AsSpan();

        var startupInfo = new STARTUPINFOW
        {
            cb = (uint)sizeof(STARTUPINFOW),
            dwFlags = STARTUPINFOW_FLAGS.STARTF_USESHOWWINDOW,
            wShowWindow = (ushort)SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE
        };

        if (!PInvoke.CreateProcess(
            executablePath,
            ref commandSpan,
            null,
            null,
            false,
            PROCESS_CREATION_FLAGS.DETACHED_PROCESS,
            null,
            null,
            in startupInfo,
            out var processInfo))
        {
            return null;
        }

        if (!processInfo.hThread.IsNull)
        {
            _ = PInvoke.CloseHandle(processInfo.hThread);
        }

        if (!processInfo.hProcess.IsNull)
        {
            _ = PInvoke.CloseHandle(processInfo.hProcess);
        }

        return (int)processInfo.dwProcessId;
    }

    private static HWND FindChild(HWND parent, PixelPoint screenPoint)
    {
        return Win32WindowList.GetChildren(parent).Find(child =>
            PInvoke.GetAncestor(child, GET_ANCESTOR_FLAGS.GA_PARENT) == parent && TakesClickAt(child, screenPoint));
    }

    private static unsafe bool TakesClickAt(HWND window, PixelPoint screenPoint)
    {
        var exStyle = unchecked((uint)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE));
        if (!PInvoke.IsWindowVisible(window) || !PInvoke.IsWindowEnabled(window) ||
            (exStyle & (uint)WINDOW_EX_STYLE.WS_EX_TRANSPARENT) != 0 ||
            !PInvoke.GetWindowRect(window, out var bounds) ||
            screenPoint.X < bounds.left || screenPoint.X >= bounds.right ||
            screenPoint.Y < bounds.top || screenPoint.Y >= bounds.bottom)
        {
            return false;
        }

        // A transparent container can still have an opaque child.
        if (FindChild(window, screenPoint) != HWND.Null)
        {
            return true;
        }

        // Labels and group boxes pass clicks through to sibling controls.
        nuint hit = 0;
        _ = PInvoke.SendMessageTimeout(
            window,
            PInvoke.WM_NCHITTEST,
            default,
            PackPoint(ToUnitsOf(window, screenPoint)),
            SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG,
            100,
            &hit);
        return unchecked((int)hit) != PInvoke.HTTRANSPARENT;
    }

    private static MODIFIERKEYS_FLAGS ToModifierFlags(PointerModifiers modifiers)
    {
        var flags = (MODIFIERKEYS_FLAGS)0;
        if ((modifiers & PointerModifiers.Control) != 0)
        {
            flags |= MODIFIERKEYS_FLAGS.MK_CONTROL;
        }

        if ((modifiers & PointerModifiers.Shift) != 0)
        {
            flags |= MODIFIERKEYS_FLAGS.MK_SHIFT;
        }

        return flags;
    }

    private static PixelRect ToPixelRect(RECT rect)
    {
        return new PixelRect(rect.left, rect.top, rect.Width, rect.Height);
    }

    private static PixelPoint? ClientToScreen(nint handle, PixelPoint clientPoint)
    {
        var point = new Point(clientPoint.X, clientPoint.Y);
        return PInvoke.ClientToScreen(new HWND(handle), ref point) ? new PixelPoint(point.X, point.Y) : null;
    }

    private static PixelPoint ToUnitsOf(HWND window, PixelPoint screenPoint)
    {
        using var dpi = EnterDpiAwareness(PerMonitorAwareV2);
        var point = new Point(screenPoint.X, screenPoint.Y);
        PInvoke.PhysicalToLogicalPointForPerMonitorDPI(window, ref point);
        return new PixelPoint(point.X, point.Y);
    }

    internal static IDisposable EnterDpiAwarenessOf(HWND window)
    {
        return EnterDpiAwareness(PInvoke.GetWindowDpiAwarenessContext(window));
    }

    private static DpiScope EnterDpiAwareness(DPI_AWARENESS_CONTEXT context)
    {
        return new DpiScope(PInvoke.SetThreadDpiAwarenessContext(context));
    }

    private static LPARAM PackPoint(PixelPoint point)
    {
        return new((nint)(uint)((point.X & 0xFFFF) | (point.Y << 16)));
    }

    private bool Post(nint handle, uint message, WPARAM wParam, LPARAM lParam)
    {
        MessageSending?.Invoke(handle, (int)message);
        return PInvoke.PostMessage(new HWND(handle), message, wParam, lParam);
    }

    private sealed class DpiScope(DPI_AWARENESS_CONTEXT previous) : IDisposable
    {
        public void Dispose()
        {
            PInvoke.SetThreadDpiAwarenessContext(previous);
        }
    }

    private sealed class TimerResolutionScope : IDisposable
    {
        private const uint OneMillisecond = 1;

        internal TimerResolutionScope()
        {
            _ = PInvoke.timeBeginPeriod(OneMillisecond);
        }

        public void Dispose()
        {
            _ = PInvoke.timeEndPeriod(OneMillisecond);
        }
    }
}
