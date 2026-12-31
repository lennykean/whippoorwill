using System;
using System.Threading;

using Whippoorwill.Abstractions;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Memory;
using Windows.Win32.System.Ole;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Whippoorwill.Win32;

internal sealed unsafe class Win32Clipboard : ISystemClipboard
{
    private const uint UnicodeTextFormat = (uint)CLIPBOARD_FORMAT.CF_UNICODETEXT;
    private const int OpenAttempts = 5;
    private const int OpenRetryDelayMs = 10;

    public string? ReadText()
    {
        Open(HWND.Null);
        try
        {
            var handle = PInvoke.IsClipboardFormatAvailable(UnicodeTextFormat)
                ? PInvoke.GetClipboardData(UnicodeTextFormat)
                : HANDLE.Null;
            if (handle == HANDLE.Null)
            {
                return null;
            }

            var hglobal = new HGLOBAL(handle.Value);
            var ptr = PInvoke.GlobalLock(hglobal);
            if (ptr is null)
            {
                throw new ToolException(ToolErrors.ClipboardUnavailable);
            }

            try
            {
                var count = Math.Min(PInvoke.GlobalSize(hglobal) / sizeof(char), (nuint)ClipboardText.MaxLength + 1);
                var buffer = new ReadOnlySpan<char>(ptr, (int)count);
                var end = buffer.IndexOf('\0');

                // Read one extra character to distinguish an exact fit from truncated text.
                return new string(end < 0 ? buffer : buffer[..end]);
            }
            finally
            {
                _ = PInvoke.GlobalUnlock(hglobal);
            }
        }
        finally
        {
            _ = PInvoke.CloseClipboard();
        }
    }

    public void WriteText(string text)
    {
        // EmptyClipboard assigns ownership to the opener. A message-only window never takes focus.
        HWND owner;
        fixed (char* name = "STATIC")
        {
            owner = PInvoke.CreateWindowEx(
                default, new PCWSTR(name), default, default, 0, 0, 0, 0,
                HWND.HWND_MESSAGE, HMENU.Null, HINSTANCE.Null, null);
        }

        if (owner == HWND.Null)
        {
            throw new ToolException(ToolErrors.ClipboardUnavailable);
        }

        try
        {
            Open(owner);
            try
            {
                Replace(text);
            }
            finally
            {
                _ = PInvoke.CloseClipboard();
            }
        }
        finally
        {
            _ = PInvoke.DestroyWindow(owner);
        }
    }

    private static void Replace(string text)
    {
        var byteLength = checked((nuint)(text.Length + 1) * sizeof(char));
        var hglobal = PInvoke.GlobalAlloc(GLOBAL_ALLOC_FLAGS.GMEM_MOVEABLE, byteLength);
        var ptr = hglobal == HGLOBAL.Null ? null : PInvoke.GlobalLock(hglobal);
        if (ptr is null)
        {
            _ = PInvoke.GlobalFree(hglobal);
            throw new ToolException(ToolErrors.ClipboardUnavailable);
        }

        var destination = new Span<char>(ptr, text.Length + 1);
        text.AsSpan().CopyTo(destination);
        destination[text.Length] = '\0';
        _ = PInvoke.GlobalUnlock(hglobal);

        // Allocate before clearing the clipboard. Windows takes ownership only on success.
        if (!PInvoke.EmptyClipboard())
        {
            _ = PInvoke.GlobalFree(hglobal);
            throw new ToolException(ToolErrors.ClipboardUnavailable);
        }

        if (PInvoke.SetClipboardData(UnicodeTextFormat, new HANDLE(hglobal.Value)) == HANDLE.Null)
        {
            _ = PInvoke.GlobalFree(hglobal);
            throw new ToolException(
                ToolErrors.ClipboardUnavailable,
                "Windows cleared the clipboard but refused the replacement. The previous contents may be lost.");
        }
    }

    /// <summary>Retries brief clipboard contention with other processes.</summary>
    private static void Open(HWND owner)
    {
        for (var attempt = 1; !PInvoke.OpenClipboard(owner); attempt++)
        {
            if (attempt == OpenAttempts)
            {
                throw new ToolException(ToolErrors.ClipboardUnavailable);
            }

            Thread.Sleep(OpenRetryDelayMs);
        }
    }
}
