using System;
using System.Runtime.InteropServices;
using System.Threading;

using Whippoorwill.Abstractions;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.Storage.Xps;

namespace Whippoorwill.Win32;

internal sealed class Win32WindowCapture(IWin32Platform win32, Win32Thumbnail thumbnail) : IScreenCapture, IDisposable
{
    private const long MaxPixels = 24000000;
    private const int FirstFrameMs = 30;

    private readonly Win32GraphicsCapture _graphicsCapture = new();

    public void Dispose()
    {
        _graphicsCapture.Dispose();
    }

    public void RequestFrame(WindowInfo window)
    {
        thumbnail.RequestFrame(window);
    }

    public WindowImage? CaptureClientArea(WindowInfo window)
    {
        var (handle, width, height) = (window.Handle, window.Width, window.Height);
        if (window.Minimized || width <= 0 || height <= 0 || (long)width * height > MaxPixels)
        {
            return null;
        }

        RequestFrame(window);

        // PrintWindow can block on an unresponsive window.
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        var printed = win32.IsWindowAnswering(handle) ? Print(handle, width, height) : null;
        var pixels = printed;
        if (pixels is null || IsBlack(pixels))
        {
            // Graphics Capture can read the last frame without a response from the window.
            pixels = _graphicsCapture.TryCaptureClientBgrx(handle, width, height) ?? pixels;
        }

        // Both capture paths can return black before the first paint.
        if (printed is not null && IsBlack(pixels))
        {
            Thread.Sleep(FirstFrameMs);
            pixels = Print(handle, width, height) ?? pixels;
        }

        return pixels is null ? null : new WindowImage(width, height, pixels);
    }

    internal static bool IsBlack(ReadOnlySpan<byte> bgrx)
    {
        return !MemoryMarshal.Cast<byte, uint>(bgrx).ContainsAnyExcept(0u, 0xFF000000u);
    }

    private static byte[]? Print(nint handle, int width, int height)
    {
        // DPI-unaware apps print at their logical client size.
        var window = new HWND(handle);
        var (ownWidth, ownHeight) = GetOwnSize(window);
        using var surface = Win32DibSection.TryCreate(ownWidth, ownHeight);
        if (surface is null)
        {
            return null;
        }

        // A screen copy would include any covering windows.
        const PRINT_WINDOW_FLAGS flags =
            PRINT_WINDOW_FLAGS.PW_CLIENTONLY | (PRINT_WINDOW_FLAGS)PInvoke.PW_RENDERFULLCONTENT;
        if (!PInvoke.PrintWindow(window, surface.MemoryDc, flags))
        {
            return null;
        }

        return (ownWidth, ownHeight) == (width, height)
            ? surface.Pixels.ToArray()
            : Enlarge(surface, ownWidth, ownHeight, width, height);
    }

    private static (int Width, int Height) GetOwnSize(HWND window)
    {
        using var dpi = Win32Platform.EnterDpiAwarenessOf(window);
        return PInvoke.GetClientRect(window, out var area) ? (area.Width, area.Height) : default;
    }

    /// <summary>Scales a DPI-unaware application's logical pixels to the displayed size.</summary>
    private static byte[]? Enlarge(Win32DibSection from, int ownWidth, int ownHeight, int width, int height)
    {
        using var enlarged = Win32DibSection.TryCreate(width, height);
        if (enlarged is null)
        {
            return null;
        }

        _ = PInvoke.SetStretchBltMode(enlarged.MemoryDc, STRETCH_BLT_MODE.HALFTONE);
        return PInvoke.StretchBlt(
            enlarged.MemoryDc, 0, 0, width, height, from.MemoryDc, 0, 0, ownWidth, ownHeight, ROP_CODE.SRCCOPY)
                ? enlarged.Pixels.ToArray()
                : null;
    }
}
