using System;
using System.Threading;
using System.Threading.Tasks;

namespace Whippoorwill.Abstractions;

/// <summary>Edits text and sends supported keys to a previously identified field or selection.</summary>
/// <remarks>
/// A returned <see cref="TextTarget"/> can be reused for the next operation. A null result requires a new click.
/// Cancellation after dispatch may cause <see cref="ToolErrors.PartialInput"/>. Check what arrived before retrying.
/// </remarks>
public interface IKeyboardDispatcher
{
    /// <summary>Checks whether a fresh click is needed before reusing a field.</summary>
    ValueTask<bool> NeedsClickAsync(TextTarget target, CancellationToken cancellationToken);

    /// <summary>Inserts printable text at the caret or replaces the selection.</summary>
    ValueTask<TextTarget?> TypeTextAsync(TextTarget target, string text, CancellationToken cancellationToken);

    /// <summary>Inserts clipboard text. Line breaks may send Enter and move focus or submit a form.</summary>
    ValueTask<TextTarget?> PasteTextAsync(TextTarget target, string text, CancellationToken cancellationToken);

    /// <summary>Applies a key or chord. Unfocused selections allow only direct editing actions.</summary>
    ValueTask<TextTarget?> PressKeyAsync(TextTarget target, string key, CancellationToken cancellationToken);

    /// <summary>Replaces the entire field, including any unselected text.</summary>
    ValueTask SetValueAsync(PointerTarget target, string value, CancellationToken cancellationToken);

    /// <summary>Reads selected text or raises <see cref="ToolErrors.SelectionEmpty"/> if none is selected.</summary>
    ValueTask<string> ReadSelectionAsync(TextTarget target, CancellationToken cancellationToken);

    /// <summary>Deletes only if <paramref name="save"/> succeeds and the selection still matches.</summary>
    ValueTask<TextTarget?> CutSelectionAsync(
        TextTarget target,
        Action<string> save,
        CancellationToken cancellationToken);
}
