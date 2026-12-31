using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

internal sealed class UiaSelectionReader(UiaTree tree)
{
    private const int MaxDepth = 24;
    private const int MaxElements = 200;

    /// <summary>Returns selected text, an empty string for no selection, or null if unavailable.</summary>
    /// <exception cref="ToolException">The tracked editor can no longer be verified.</exception>
    internal async ValueTask<string?> ReadAsync(KeyboardTarget target, CancellationToken cancellationToken)
    {
        if (target.Focus is BrowserFocus browser &&
            await browser.SelectionOwnerAsync(cancellationToken).ConfigureAwait(false) is { } editor)
        {
            return editor.ReadSelection(ClipboardText.MaxLength + 1);
        }

        string? selected = null;
        foreach (var (element, _) in tree.Read(target.Receiver, MaxDepth, withValues: false).Take(MaxElements))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // One extra character lets the caller reject an oversized selection instead of copying part of it.
            selected = element.ReadSelection(ClipboardText.MaxLength + 1) ?? selected;
            if (!string.IsNullOrEmpty(selected))
            {
                break;
            }
        }

        return selected;
    }
}
