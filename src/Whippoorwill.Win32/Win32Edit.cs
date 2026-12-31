using System;

using Whippoorwill.Abstractions;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Whippoorwill.Win32;

internal readonly unsafe struct Win32Edit(nint handle)
{
    private const uint TimeoutMs = 1000;

    private const SEND_MESSAGE_TIMEOUT_FLAGS Flags =
        SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG | SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ERRORONEXIT;

    private readonly HWND _window = new(handle);

    internal bool IsProtected(bool forWrite)
    {
        var style = PInvoke.GetWindowLong(_window, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        return style == 0 || (style & PInvoke.ES_PASSWORD) != 0 ||
            (forWrite && (style & PInvoke.ES_READONLY) != 0) ||
            !Send(PInvoke.EM_GETPASSWORDCHAR, out var mask) || mask != 0;
    }

    internal bool TryReplaceSelection(string text)
    {
        return SendText(PInvoke.EM_REPLACESEL, new WPARAM(1), text, out _);
    }

    internal bool TrySelectAll()
    {
        return Send(PInvoke.EM_SETSEL, out _, default, new LPARAM(-1));
    }

    internal bool IsAllSelected()
    {
        return TryGetRange(out var start, out var end) && start == 0 &&
            Send(PInvoke.WM_GETTEXTLENGTH, out var length) && end >= length;
    }

    /// <summary>Returns the undo state, or null if the control does not respond.</summary>
    internal bool? CanUndo()
    {
        return Send(PInvoke.EM_CANUNDO, out var result) ? result != 0 : null;
    }

    internal bool TryUndo()
    {
        return Send(PInvoke.EM_UNDO, out _);
    }

    internal EditSelection? ReadSelection()
    {
        if (IsProtected(forWrite: false) || !TryGetRange(out var start, out var end))
        {
            return null;
        }

        if (end == start)
        {
            return new EditSelection(string.Empty, start);
        }

        if (end - start > ClipboardText.MaxLength || !Send(PInvoke.WM_GETTEXTLENGTH, out var length))
        {
            return null;
        }

        // A cut would delete the entire selection even if we copied only part of it.
        var capacity = (int)Math.Min(length, 1024 * 1024);
        if (end > (uint)capacity)
        {
            return null;
        }

        var buffer = new char[capacity + 1];
        fixed (char* ptr = buffer)
        {
            if (!Send(PInvoke.WM_GETTEXT, out var copied, new WPARAM((nuint)buffer.Length), new LPARAM((nint)ptr)) ||
                copied < end || copied > (nuint)capacity)
            {
                return null;
            }
        }

        return new EditSelection(new string(buffer, (int)start, (int)(end - start)), start);
    }

    /// <summary>Checks whether a selection or full-field replacement fits without truncation.</summary>
    internal bool HasRoomFor(int inserted, bool replacesAll)
    {
        if (!Send(PInvoke.EM_GETLIMITTEXT, out var limit))
        {
            return false;
        }

        if (replacesAll)
        {
            return (nuint)inserted <= limit;
        }

        if (!Send(PInvoke.WM_GETTEXTLENGTH, out var length))
        {
            return false;
        }

        if (length <= limit && (nuint)inserted <= limit - length)
        {
            return true;
        }

        // The selected text frees space for the replacement.
        if (!TryGetRange(out var start, out var end) || end > length)
        {
            return false;
        }

        var retained = length - (end - start);
        return retained <= limit && (nuint)inserted <= limit - retained;
    }

    private bool TryGetRange(out uint start, out uint end)
    {
        uint first = 0;
        uint last = 0;
        var sent = Send(PInvoke.EM_GETSEL, out _, new WPARAM((nuint)(&first)), new LPARAM((nint)(&last)));
        start = first;
        end = last;
        return sent && end >= start;
    }

    private bool SendText(uint message, WPARAM wParam, string text, out nuint result)
    {
        fixed (char* ptr = text)
        {
            return Send(message, out result, wParam, new LPARAM((nint)ptr));
        }
    }

    private bool Send(uint message, out nuint result, WPARAM wParam = default, LPARAM lParam = default)
    {
        nuint response = 0;
        var sent = PInvoke.SendMessageTimeout(_window, message, wParam, lParam, Flags, TimeoutMs, &response);
        result = response;
        return sent != 0;
    }
}
