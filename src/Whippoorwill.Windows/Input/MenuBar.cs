using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

internal sealed class MenuBar(IWin32Platform win32, ICursorOverlay cursor) : IMenuBar
{
    /// <summary>Cursor position at the menu bar's left edge, above the client area.</summary>
    private static readonly PixelPoint Place = new(24, -10);

    public IReadOnlyList<MenuItem> Read(WindowInfo window)
    {
        return win32.ReadMenu(window.Handle);
    }

    public async ValueTask ChooseAsync(WindowInfo window, MenuItem item, CancellationToken cancellationToken)
    {
        using var visit = await cursor
            .VisitAsync(new PointerTarget(window, Place), new CursorAct("Menu"), cancellationToken)
            .ConfigureAwait(false);
        var isUnchanged = win32.GetWindowProcessId(window.Handle) == window.ProcessId &&
            win32.IsWindowEnabled(window.Handle) &&
            Read(window).Contains(item);
        if (!isUnchanged)
        {
            throw new ToolException(ToolErrors.WindowChanged, "The window or its menu changed meanwhile.");
        }

        win32.EnsureInputAllowed(window, cancellationToken);
        if (!win32.PostMenuCommand(window.Handle, item.Command))
        {
            throw new ToolException(ToolErrors.InputRejected);
        }
    }
}
