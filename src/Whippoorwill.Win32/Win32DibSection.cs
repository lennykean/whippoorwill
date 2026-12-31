using System;
using System.Runtime.CompilerServices;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace Whippoorwill.Win32;

internal sealed unsafe class Win32DibSection : IDisposable
{
    private readonly HBITMAP _dib;
    private readonly HGDIOBJ _previousBitmap;
    private readonly byte* _bits;
    private bool _disposed;

    private Win32DibSection(HDC memoryDc, HBITMAP dib, HGDIOBJ previousBitmap, byte* bits, int byteCount)
    {
        MemoryDc = memoryDc;
        _dib = dib;
        _previousBitmap = previousBitmap;
        _bits = bits;
        ByteCount = byteCount;
    }

    internal HDC MemoryDc { get; }

    internal int ByteCount { get; }

    internal nint Address => (nint)_bits;

    internal Span<byte> Pixels
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return new Span<byte>(_bits, ByteCount);
        }
    }

    internal static Win32DibSection? TryCreate(int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue / 4)
        {
            return null;
        }

        var screenDc = PInvoke.GetDC(HWND.Null);
        var memDc = PInvoke.CreateCompatibleDC(screenDc);
        if (memDc == HDC.Null)
        {
            _ = PInvoke.ReleaseDC(HWND.Null, screenDc);
            return null;
        }

        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)Unsafe.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = (uint)BI_COMPRESSION.BI_RGB
            }
        };

        void* bits;
        var dib = PInvoke.CreateDIBSection(memDc, &bmi, DIB_USAGE.DIB_RGB_COLORS, &bits, HANDLE.Null, 0);
        _ = PInvoke.ReleaseDC(HWND.Null, screenDc);
        if (dib == HBITMAP.Null || bits is null)
        {
            PInvoke.DeleteDC(memDc);
            return null;
        }

        var previous = PInvoke.SelectObject(memDc, new HGDIOBJ(dib.Value));
        return new Win32DibSection(memDc, dib, previous, (byte*)bits, width * height * 4);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        PInvoke.SelectObject(MemoryDc, _previousBitmap);
        PInvoke.DeleteObject(new HGDIOBJ(_dib.Value));
        PInvoke.DeleteDC(MemoryDc);
    }
}
