using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Whippoorwill.Win32;

/// <summary>Creates a click-through overlay that never takes keyboard focus.</summary>
internal sealed unsafe class Win32OverlayWindow(string className)
{
    private readonly Lazy<bool> _registered = new(() => Register(className));

    internal HWND Create(int width, int height, WINDOW_EX_STYLE extraStyle = default)
    {
        if (!_registered.Value)
        {
            return HWND.Null;
        }

        const WINDOW_EX_STYLE style = WINDOW_EX_STYLE.WS_EX_NOACTIVATE |
            WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW;
        fixed (char* name = className)
        {
            return PInvoke.CreateWindowEx(
                style | extraStyle,
                new PCWSTR(name),
                default,
                WINDOW_STYLE.WS_POPUP,
                0,
                0,
                width,
                height,
                HWND.Null,
                HMENU.Null,
                new HINSTANCE(PInvoke.GetModuleHandle((PCWSTR)null).Value),
                null);
        }
    }

    private static bool Register(string className)
    {
        fixed (char* name = className)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)Unsafe.SizeOf<WNDCLASSEXW>(),
                lpfnWndProc = &HandleMessage,
                hInstance = new HINSTANCE(PInvoke.GetModuleHandle((PCWSTR)null).Value),
                lpszClassName = new PCWSTR(name)
            };
            return PInvoke.RegisterClassEx(in windowClass) != 0;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT HandleMessage(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        if (message == PInvoke.WM_NCHITTEST)
        {
            return new LRESULT(PInvoke.HTTRANSPARENT);
        }

        if (message == PInvoke.WM_MOUSEACTIVATE)
        {
            return new LRESULT((nint)PInvoke.MA_NOACTIVATE);
        }

        return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
    }
}
