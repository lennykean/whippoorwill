using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;

using Whippoorwill.Abstractions;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Whippoorwill.Win32;

internal sealed unsafe class Win32LayeredOverlay : IWin32LayeredOverlay
{
    internal const string WindowClassName = "WhippoorwillLayeredOverlay";

    private static readonly HWND TopMost = new(-1);
    private static readonly Win32OverlayWindow Overlay = new(WindowClassName);

    private readonly HWND _hwnd;
    private readonly Win32DibSection _surface;
    private readonly Win32PreciseTimer _timer = new();

    private Win32LayeredOverlay(HWND hwnd, Win32DibSection surface)
    {
        _hwnd = hwnd;
        _surface = surface;
    }

    public nint Pixels => _surface.Address;

    internal static Win32LayeredOverlay? TryCreate(int width, int height)
    {
        if (Win32DibSection.TryCreate(width, height) is not { } surface)
        {
            return null;
        }

        var hwnd = Overlay.Create(width, height, WINDOW_EX_STYLE.WS_EX_LAYERED | WINDOW_EX_STYLE.WS_EX_TOPMOST);
        if (hwnd == HWND.Null)
        {
            surface.Dispose();
            return null;
        }

        return new Win32LayeredOverlay(hwnd, surface);
    }

    public bool Present(PixelRect part, PixelPoint place, byte opacity)
    {
        var blend = new BLENDFUNCTION
        {
            BlendOp = (byte)PInvoke.AC_SRC_OVER,
            SourceConstantAlpha = opacity,
            AlphaFormat = (byte)PInvoke.AC_SRC_ALPHA
        };
        return PInvoke.UpdateLayeredWindow(
            _hwnd,
            HDC.Null,
            new Point(place.X, place.Y),
            new SIZE(part.Width, part.Height),
            _surface.MemoryDc,
            new Point(part.X, part.Y),
            default,
            blend,
            UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA);
    }

    public bool BringToFront()
    {
        const SET_WINDOW_POS_FLAGS flags =
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE |
            SET_WINDOW_POS_FLAGS.SWP_NOSIZE |
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE |
            SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW;
        return PInvoke.SetWindowPos(_hwnd, TopMost, 0, 0, 0, 0, flags);
    }

    public void Wait(EventWaitHandle wake, int milliseconds)
    {
        while (PInvoke.PeekMessage(out var message, _hwnd, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
        {
            PInvoke.TranslateMessage(in message);
            PInvoke.DispatchMessage(in message);
        }

        _timer.Start(GetDelay(milliseconds));
        WaitHandle.WaitAny([wake, _timer]);
    }

    public void Dispose()
    {
        _timer.Dispose();
        _surface.Dispose();
        PInvoke.DestroyWindow(_hwnd);
    }

    /// <summary>Rounds a timestamp up to the next display refresh.</summary>
    internal static long FindRefresh(long earliest, long refresh, long period)
    {
        var early = (refresh - earliest) % period;
        return earliest + (early < 0 ? early + period : early);
    }

    /// <summary>Aligns frames to refresh timing without blocking in DwmFlush while the display sleeps.</summary>
    private static TimeSpan GetDelay(int milliseconds)
    {
        var delay = TimeSpan.FromMilliseconds(milliseconds);
        var timing = new DWM_TIMING_INFO { cbSize = (uint)sizeof(DWM_TIMING_INFO) };
        if (PInvoke.DwmGetCompositionTimingInfo(HWND.Null, &timing).Failed || timing.qpcRefreshPeriod == 0)
        {
            return delay;
        }

        var now = Stopwatch.GetTimestamp();
        var earliest = now + (milliseconds * Stopwatch.Frequency / 1000);
        var refresh = FindRefresh(earliest, (long)timing.qpcVBlank, (long)timing.qpcRefreshPeriod);
        return Stopwatch.GetElapsedTime(now, refresh);
    }
}
