using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

/// <summary>Tracks the clicked field separately from focus changes caused by later keys.</summary>
internal sealed class BrowserFocus(
    BrowserFocusReader reader,
    WindowInfo window,
    nint receiver,
    Task<List<FocusOwner>> clicked,
    Task<List<FocusOwner>>? pressed = null,
    FocusOwner? previousPalette = null) : IKeyboardFocus
{
    public ValueTask<bool> HasMovedAsync(bool isNamed, CancellationToken cancellationToken)
    {
        return reader.ObserveAsync(() => HasMovedAsync(isNamed), cancellationToken);
    }

    public ValueTask<IKeyboardFocus?> EnsureCanTypeAsync(
        bool lineBreak,
        bool firstLine,
        CancellationToken cancellationToken)
    {
        return reader.ObserveAsync(CheckAsync, cancellationToken);

        async Task<IKeyboardFocus?> CheckAsync()
        {
            var owners = await GetOwnersAsync().ConfigureAwait(false);
            var sample = reader.ReadFocused(receiver, window, owners, follow: !firstLine);
            if (!sample.CanType(lineBreak))
            {
                throw new ToolException(ToolErrors.UnsupportedInput, "An action control has keyboard focus.");
            }

            if (!firstLine || owners.Exists(owner => owner.TakesText) ||
                reader.FindOpenedEditor(sample) is not { } field)
            {
                return null;
            }

            var opened = Task.FromResult<List<FocusOwner>>([field]);
            return new BrowserFocus(reader, window, receiver, clicked, opened);
        }
    }

    public ValueTask<UiaElement?> FindFocusedAsync(CancellationToken cancellationToken)
    {
        return reader.ObserveAsync(() => Task.FromResult(reader.ReadFocused(receiver)), cancellationToken);
    }

    public ValueTask<bool> WaitForMoveAsync(UiaElement? previous, CancellationToken cancellationToken)
    {
        return reader.ObserveAsync(() => reader.WaitForMoveAsync(receiver, previous), cancellationToken);
    }

    internal ValueTask<UiaElement?> SelectionOwnerAsync(CancellationToken cancellationToken)
    {
        return reader.ObserveAsync(FindAsync, cancellationToken);

        async Task<UiaElement?> FindAsync()
        {
            var owners = await GetOwnersAsync().ConfigureAwait(false);
            var sample = reader.ReadFocused(receiver, window, owners, follow: false);
            var editor = sample.Editor;
            if (sample.Focused is null || (editor is null && owners.Exists(owner => owner.TakesText)))
            {
                throw new ToolException(ToolErrors.ClickRequired);
            }

            return editor;
        }
    }

    public IKeyboardFocus AfterEdit()
    {
        var settled = reader.SettleAfterEditAsync(pressed);
        return new BrowserFocus(reader, window, receiver, clicked, settled, previousPalette);
    }

    public IKeyboardFocus AfterPageKey()
    {
        var editor = ActiveEditor();
        var palette = editor?.Results is not null ? editor : previousPalette;
        var after = reader.SettleAfterKeyAsync(window, receiver, clicked, palette, editor);
        return new BrowserFocus(reader, window, receiver, clicked, after);
    }

    public IKeyboardFocus AfterNavigation()
    {
        var palette = ActiveEditor() is { Results: not null } editor ? editor : null;
        var next = reader.SettleAfterKeyAsync(window, receiver, previousPalette: palette);
        return new BrowserFocus(reader, window, receiver, next, previousPalette: palette);
    }

    internal ValueTask<bool> MatchesAsync(HitTarget hit, UiaElement editor, CancellationToken cancellationToken)
    {
        return reader.ObserveAsync(
            () => reader.MatchesAsync(window, hit, editor, cancellationToken), cancellationToken);
    }

    internal bool Recognizes(UiaElement control, UiaTree tree)
    {
        return clicked.IsCompletedSuccessfully && clicked.Result.Exists(owner => tree.AreSame(owner.Control, control));
    }

    private FocusOwner? ActiveEditor()
    {
        var observed = pressed is { IsCompletedSuccessfully: true, Result.Count: > 0 } ? pressed : clicked;
        return observed.IsCompletedSuccessfully
            ? observed.Result.FindLast(owner => owner.TakesText)
            : null;
    }

    private async Task<bool> HasMovedAsync(bool isNamed)
    {
        var owners = await GetOwnersAsync().ConfigureAwait(false);
        if (isNamed && pressed is not null)
        {
            var original = await clicked.ConfigureAwait(false);
            if (owners.FindLast(owner => owner.TakesText) is not { } editor)
            {
                owners = original;
            }
            else if (!original.Contains(editor))
            {
                return true;
            }
        }

        return reader.HasMoved(receiver, window, owners, mayFollow: !isNamed);
    }

    private async ValueTask<List<FocusOwner>> GetOwnersAsync()
    {
        var owners = await clicked.ConfigureAwait(false);
        if (pressed is null)
        {
            return owners;
        }

        var after = await pressed.ConfigureAwait(false);
        return after.Count == 0 ? owners : after;
    }
}
