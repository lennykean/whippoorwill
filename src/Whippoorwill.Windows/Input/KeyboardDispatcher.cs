using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

internal sealed class KeyboardDispatcher(
    IWin32Platform win32,
    NativeEditInput edits,
    WindowHitTester hitTester,
    BrowserPageInvoker page,
    UiaSelectionReader selection,
    InputSender sender,
    ICursorOverlay cursor,
    TimeProvider time) : IKeyboardDispatcher
{
    /// <summary>Limits the cost of sending text one character at a time.</summary>
    private const int MaxKeys = 2048;

    private static readonly TimeSpan KeyPause = TimeSpan.FromMilliseconds(3);
    private static readonly TimeSpan ResumePause = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan FocusPause = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan FocusWait = TimeSpan.FromMilliseconds(300);

    public async ValueTask<bool> NeedsClickAsync(TextTarget target, CancellationToken cancellationToken)
    {
        if (target is PageSelection selected)
        {
            return !page.IsCurrent(selected, cancellationToken);
        }

        var keyboard = RequireKeyboard(target);
        if (await HasLostFocusAsync(keyboard, isNamed: true, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        var hit = hitTester.FindReceiver(target.Field);
        var editor = hitTester.EnsureTextTarget(target.Field, hit, cancellationToken);
        if (hit.Receiver != keyboard.Receiver)
        {
            return true;
        }

        if (target.Field.Locator is not null || keyboard.Focus is not BrowserFocus browser)
        {
            return false;
        }

        return editor is null || !await browser.MatchesAsync(hit, editor, cancellationToken).ConfigureAwait(false);
    }

    public ValueTask<TextTarget?> TypeTextAsync(
        TextTarget target,
        string text,
        CancellationToken cancellationToken)
    {
        return InsertAsync(target, text, paste: false, cancellationToken);
    }

    public ValueTask<TextTarget?> PasteTextAsync(
        TextTarget target,
        string text,
        CancellationToken cancellationToken)
    {
        return InsertAsync(target, text, paste: true, cancellationToken);
    }

    public async ValueTask<TextTarget?> PressKeyAsync(
        TextTarget target,
        string key,
        CancellationToken cancellationToken)
    {
        var chordName = key.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        if (target is PageSelection selected)
        {
            if (chordName is not ("CTRL+A" or "CONTROL+A") || selected.Element.Role != "Edit")
            {
                throw new ToolException(
                    ToolErrors.WindowUnavailable, "Only Ctrl+A works in a web field selected without keyboard focus.");
            }

            using var select = await VisitAsync(target, "Key", cancellationToken).ConfigureAwait(false);
            return page.SelectAll(selected, cancellationToken);
        }

        var keyboard = RequireKeyboard(target);
        var isEdit = edits.IsEdit(keyboard.Receiver);
        Action<KeyboardTarget, CancellationToken>? chord = isEdit ? chordName switch
        {
            "CTRL+A" or "CONTROL+A" => edits.SelectAll,
            "CTRL+Z" or "CONTROL+Z" => edits.Undo,
            _ => null
        } : null;
        var code = Win32Keys.Find(key);
        if (chord is null && code == 0)
        {
            throw new ToolException(
                ToolErrors.UnsupportedKey, "Chords work only as Ctrl+A and Ctrl+Z in native edit controls.");
        }

        using var visit = await VisitAsync(keyboard, "Key", cancellationToken).ConfigureAwait(false);
        EnsureReady(keyboard);

        await EnsureFocusedAsync(keyboard, cancellationToken).ConfigureAwait(false);
        if (chord is not null)
        {
            chord(keyboard, cancellationToken);
            return keyboard;
        }

        if (isEdit)
        {
            edits.EnsureWritable(keyboard.Receiver);
        }

        await sender.SendAsync(ensurePosted =>
        {
            EnsureCanSend(keyboard, cancellationToken);
            PostKey(keyboard, code, ensurePosted);
            return ValueTask.CompletedTask;
        }).ConfigureAwait(false);
        if (Win32Keys.MayMoveFocus(code))
        {
            return FollowFocus(keyboard);
        }

        return Win32Keys.CanNavigatePage(code)
            ? keyboard with { Focus = keyboard.Focus?.AfterPageKey() }
            : AfterEdit(keyboard);
    }

    public async ValueTask SetValueAsync(PointerTarget target, string value, CancellationToken cancellationToken)
    {
        if (value.Length > ClipboardText.MaxLength || value.Contains('\0'))
        {
            throw new ToolException(ToolErrors.InvalidText);
        }

        using var visit = await cursor
            .VisitAsync(target, new CursorAct("Set"), cancellationToken)
            .ConfigureAwait(false);
        var hit = hitTester.FindReceiver(target);
        if (TargetClassifier.IsChromiumWindow(target.Window.ClassName) &&
            !TargetClassifier.IsStandardEdit(hit.ClassName))
        {
            page.SetText(target, value, null, cancellationToken);
            return;
        }

        edits.SetValue(target, hit, value, cancellationToken);
    }

    public async ValueTask<string> ReadSelectionAsync(TextTarget target, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? text;
        if (target is PageSelection selected)
        {
            text = page.IsCurrent(selected, cancellationToken)
                ? selected.ReadSelection(ClipboardText.MaxLength + 1)
                : null;
        }
        else
        {
            var keyboard = RequireKeyboard(target);
            if (edits.IsEdit(keyboard.Receiver))
            {
                EnsureReady(keyboard);
                return edits.ReadSelection(keyboard.Receiver);
            }

            await EnsureFocusedAsync(keyboard, cancellationToken).ConfigureAwait(false);
            text = await selection.ReadAsync(keyboard, cancellationToken).ConfigureAwait(false);
            await EnsureFocusedAsync(keyboard, cancellationToken).ConfigureAwait(false);
        }

        return text switch
        {
            null => throw new ToolException(ToolErrors.UnsupportedAction, "This control does not expose its text."),
            "" => throw new ToolException(ToolErrors.SelectionEmpty),
            { } dots when dots.All(character => character == '•') =>
                throw new ToolException(ToolErrors.UnsupportedInput, "The field holds a password."),
            _ => text
        };
    }

    public async ValueTask<TextTarget?> CutSelectionAsync(
        TextTarget target,
        Action<string> save,
        CancellationToken cancellationToken)
    {
        if (target is not KeyboardTarget keyboard || !edits.IsEdit(keyboard.Receiver))
        {
            throw new ToolException(ToolErrors.UnsupportedAction, "Only native edit controls can be cut from.");
        }

        using var visit = await VisitAsync(keyboard, "Cut", cancellationToken).ConfigureAwait(false);
        EnsureReady(keyboard);
        edits.CutSelection(keyboard, save, cancellationToken);
        return keyboard;
    }

    private static KeyboardTarget RequireKeyboard(TextTarget target)
    {
        return target as KeyboardTarget ?? throw new ToolException(ToolErrors.KeyboardTargetUnavailable);
    }

    private static void ValidateInsertion(TextTarget target, string text, bool paste, bool isEdit)
    {
        if (target is PageSelection)
        {
            if (text.Length > ClipboardText.MaxLength || text.Any(char.IsControl))
            {
                throw new ToolException(
                    ToolErrors.InvalidText,
                    $"A web selection accepts one line of at most {ClipboardText.MaxLength} characters.");
            }

            return;
        }

        if (paste && isEdit)
        {
            return;
        }

        if (text.Length > MaxKeys)
        {
            throw new ToolException(
                ToolErrors.InvalidText,
                $"This field takes at most {MaxKeys} characters at once. Send the text in parts.");
        }

        if (paste && text.Contains('\t'))
        {
            throw new ToolException(
                ToolErrors.InvalidText, "Tabs would move to another field here. Paste the parts on their own.");
        }
    }

    private static KeyboardTarget AfterEdit(KeyboardTarget target)
    {
        return target.Focus is { } focus ? target with { Focus = focus.AfterEdit() } : target;
    }

    private KeyboardTarget? FollowFocus(KeyboardTarget target)
    {
        var hasAllFields = target.Receiver == target.Window.Handle ||
            TargetClassifier.HasFieldsWithoutWindows(win32.GetClassName(target.Receiver));
        return hasAllFields
            ? target with { MayHaveMoved = true, Focus = target.Focus?.AfterNavigation() }
            : null;
    }

    private async ValueTask<TextTarget?> InsertAsync(
        TextTarget target,
        string text,
        bool paste,
        CancellationToken cancellationToken)
    {
        var isEdit = target is KeyboardTarget keyTarget && edits.IsEdit(keyTarget.Receiver);
        ValidateInsertion(target, text, paste, isEdit);

        using var visit = await VisitAsync(target, paste ? "Paste" : "Type", cancellationToken).ConfigureAwait(false);
        if (target is PageSelection selected)
        {
            page.SetText(target.Field, text, selected, cancellationToken);
            return selected with { Range = null };
        }

        var keyboard = RequireKeyboard(target);
        EnsureReady(keyboard);
        if (TargetClassifier.IsNativeButton(win32.GetClassName(keyboard.Receiver)) ||
            (keyboard.Focus is null && TargetClassifier.IsActionRole(keyboard.Field.Role)))
        {
            throw new ToolException(ToolErrors.UnsupportedInput, "This control cannot receive text.");
        }

        await EnsureFocusedAsync(keyboard, cancellationToken).ConfigureAwait(false);
        if (isEdit)
        {
            edits.ReplaceSelection(keyboard, text, cancellationToken);
            return keyboard;
        }

        keyboard = await PostTextAsync(keyboard, text, cancellationToken).ConfigureAwait(false);
        return paste && text.AsSpan().ContainsAny('\r', '\n') ? FollowFocus(keyboard) : AfterEdit(keyboard);
    }

    private ValueTask<ICursorVisit> VisitAsync(
        TextTarget target,
        string action,
        CancellationToken cancellationToken)
    {
        return cursor.VisitAsync(target.Field, new CursorAct(action), cancellationToken);
    }

    /// <summary>Checks whether another window of this browser would receive the keys.</summary>
    private bool IsOtherWindowFocused(WindowInfo window, string receiverClass)
    {
        return TargetClassifier.IsChromium(window.ClassName, receiverClass) &&
            win32.GetRootAncestor(win32.GetFocusedWindow(window.Handle)) != window.Handle;
    }

    private bool IsChromium(KeyboardTarget target)
    {
        return TargetClassifier.IsChromium(target.Window.ClassName, win32.GetClassName(target.Receiver));
    }

    private async ValueTask<bool> HasLostFocusWithinWindowAsync(
        KeyboardTarget target,
        bool isNamed,
        CancellationToken cancellationToken)
    {
        if (target.Focus is not { } focus)
        {
            return false;
        }

        return win32.IsWindowAnswering(target.Receiver)
            ? await focus.HasMovedAsync(isNamed, cancellationToken).ConfigureAwait(false)
            : throw new ToolException(ToolErrors.WindowUnresponsive);
    }

    /// <summary>Rechecks focus after navigation settles, including one sample after the deadline.</summary>
    private async ValueTask<bool> HasLostFocusAsync(
        KeyboardTarget target,
        bool isNamed,
        CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        while (true)
        {
            var receiverClass = win32.GetClassName(target.Receiver);

            // A named field can be resolved again without posting keys to the active window.
            if (isNamed && win32.HasBrowserConflict(target.Window, receiverClass))
            {
                return true;
            }

            if (!isNamed)
            {
                win32.EnsureNoBrowserConflict(target.Window, receiverClass);
            }

            var isLast = time.GetElapsedTime(started) >= FocusWait;
            if (!IsOtherWindowFocused(target.Window, receiverClass) &&
                !await HasLostFocusWithinWindowAsync(target, isNamed, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }

            if (isLast)
            {
                return true;
            }

            await Task.Delay(FocusPause, time, cancellationToken).ConfigureAwait(false);
        }
    }

    private async ValueTask EnsureFocusedAsync(KeyboardTarget target, CancellationToken cancellationToken)
    {
        if (await HasLostFocusAsync(target, isNamed: false, cancellationToken).ConfigureAwait(false))
        {
            throw new ToolException(ToolErrors.ClickRequired);
        }

        // The user can bring this window forward while the focus query blocks.
        EnsureCanSend(target, cancellationToken);
    }

    /// <summary>Checks for delayed focus changes before sending Enter.</summary>
    private async ValueTask EnsureStillFocusedAsync(KeyboardTarget target, CancellationToken cancellationToken)
    {
        if (target.Focus is not null)
        {
            await Task.Delay(FocusWait, time, cancellationToken).ConfigureAwait(false);
            await EnsureFocusedAsync(target, cancellationToken).ConfigureAwait(false);
        }
    }

    private void EnsureCanSend(KeyboardTarget target, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureReady(target);
        var receiverClass = win32.GetClassName(target.Receiver);
        win32.EnsureNoBrowserConflict(target.Window, receiverClass);
        if (IsOtherWindowFocused(target.Window, receiverClass))
        {
            throw new ToolException(ToolErrors.ClickRequired);
        }
    }

    private void EnsureReady(KeyboardTarget target)
    {
        var (window, receiver) = (target.Window, target.Receiver);
        if (!win32.IsKeyboardReceiver(window, receiver) || (!window.Foreground && win32.IsInFront(window.Handle)))
        {
            throw new ToolException(ToolErrors.KeyboardTargetUnavailable);
        }
    }

    private void PostKey(KeyboardTarget target, int key, Action<bool> ensurePosted)
    {
        ensurePosted(win32.PostKey(target.Receiver, key, down: true));
        ensurePosted(win32.PostKey(target.Receiver, key, down: false));
    }

    private async ValueTask<KeyboardTarget> PostTextAsync(
        KeyboardTarget target,
        string text,
        CancellationToken cancellationToken)
    {
        await sender.SendAsync(async ensurePosted =>
        {
            var isChromium = IsChromium(target);
            var isFirstLine = true;
            var mayMove = true;
            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    continue;
                }

                var isStart = i == 0 || text[i - 1] is '\r' or '\n';
                var isBreak = text[i] is '\r' or '\n';

                // Auto-advance can focus Submit. Later line breaks may intentionally advance through a table.
                if (isFirstLine && isBreak)
                {
                    await EnsureStillFocusedAsync(target, cancellationToken).ConfigureAwait(false);
                }

                if ((isStart || isBreak) && target.Focus is { } focus)
                {
                    var opened = await focus.EnsureCanTypeAsync(isBreak, isFirstLine, cancellationToken)
                        .ConfigureAwait(false);
                    if (opened is not null)
                    {
                        target = target with { Focus = opened };
                    }
                }

                if (isChromium && isStart && !isBreak)
                {
                    // After a shortcut, Chromium can drop text unless an unassigned key is processed first.
                    EnsureCanSend(target, cancellationToken);
                    PostKey(target, Win32Keys.Unassigned, ensurePosted);
                    await Task.Delay(ResumePause, time, cancellationToken).ConfigureAwait(false);
                }

                var tracked = isBreak && mayMove && i + 1 < text.Length ? target.Focus : null;
                var focused = tracked is null
                    ? null
                    : await tracked.FindFocusedAsync(cancellationToken).ConfigureAwait(false);
                EnsureCanSend(target, cancellationToken);

                // Posting characters avoids keyboard layout and Caps Lock dependencies.
                if (isBreak)
                {
                    isFirstLine = false;
                    PostKey(target, Win32Keys.Enter, ensurePosted);
                }
                else
                {
                    ensurePosted(win32.PostCharacter(target.Receiver, text[i]));
                }

                // Keep UTF-16 surrogate pairs together.
                if (char.IsSurrogatePair(text, i))
                {
                    i++;
                    ensurePosted(win32.PostCharacter(target.Receiver, text[i]));
                }

                await Task.Delay(KeyPause, time, cancellationToken).ConfigureAwait(false);

                // A busy page reports late that Enter moved the focus, and the rest could press a button. An editor
                // that kept the focus once takes the other lines without this wait.
                if (tracked is not null)
                {
                    mayMove = await tracked.WaitForMoveAsync(focused, cancellationToken).ConfigureAwait(false);
                }
            }

            EnsureCanSend(target, cancellationToken);
        }).ConfigureAwait(false);
        return target;
    }
}
