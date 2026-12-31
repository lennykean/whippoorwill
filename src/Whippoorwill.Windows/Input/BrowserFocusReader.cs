using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

internal sealed class BrowserFocusReader(
    UiaTree tree,
    IWin32Platform win32,
    TimeProvider time,
    TaskScheduler? scheduler = null)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SettlePause = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(300);

    private readonly TaskFactory _queries = new(scheduler ?? TaskScheduler.Default);

    /// <summary>Bounds the caller's wait for an accessibility provider that may stop responding.</summary>
    internal async ValueTask<T> ObserveAsync<T>(Func<Task<T>> query, CancellationToken cancellationToken)
    {
        try
        {
            var pending = _queries.StartNew(query, cancellationToken).Unwrap();
            return await pending.WaitAsync(Patience, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new ToolException(ToolErrors.WindowUnresponsive);
        }
    }

    /// <summary>Identifies prior focus that must change before a different field can receive text.</summary>
    internal ValueTask<PriorFocus?> ReadPriorFocusAsync(
        PointerTarget target,
        HitTarget hit,
        PointerClick? click,
        CancellationToken cancellationToken)
    {
        return TargetClassifier.IsChromium(target.Window.ClassName, hit.ClassName)
            ? ObserveAsync(() => Task.FromResult(Read()), cancellationToken)
            : ValueTask.FromResult<PriorFocus?>(null);

        PriorFocus? Read()
        {
            var editor = FindEditorAt(hit, out var role);
            var mayOpenDialog = click is { ForTyping: false, Count: 1 } && editor is not null &&
                HasNoDialog(editor, target.Window);
            var before = new PriorFocus(editor, mayOpenDialog);
            if (editor is null && (target.Role ?? role) != "Text" &&
                (target.Locator is not UiaControlLocator named || !TargetClassifier.IsEditor(named.Element) ||
                    !tree.FindPathToWindow(named.Element).Any(part => part.Role == "Document")))
            {
                return before;
            }

            var current = FindFocused(hit.Receiver);
            if (current is null || current.Role is "Document" or "Window" or "Pane" ||
                (editor is not null && tree.AreSame(current, editor)))
            {
                return before;
            }

            // A painted editor may route repeated clicks on its text to the same hidden input.
            var highlighted = IsHighlighted(current);
            if ((editor is null || highlighted) &&
                click?.PreviousTarget is KeyboardTarget { MayHaveMoved: false, Focus: BrowserFocus prior } previous &&
                target.Locator is { } locator && previous.Field.Locator is { } last && locator.FindsSameAs(last) &&
                prior.Recognizes(editor ?? current, tree))
            {
                return before;
            }

            return before with { OtherOwner = current, Highlighted = highlighted };
        }
    }

    /// <summary>Checks editor identity before reusing a selection at the same pixel.</summary>
    internal async Task<bool> MatchesAsync(
        WindowInfo window,
        HitTarget hit,
        UiaElement editor,
        CancellationToken cancellationToken)
    {
        // Chromium can return the previous hit while the renderer resolves the new one.
        await Task.Delay(SettlePause, time, cancellationToken).ConfigureAwait(false);
        if (FindEditorAt(hit, out _) is not { } current || !tree.AreSame(editor, current))
        {
            return false;
        }

        var focused = FindFocused(hit.Receiver);
        return focused is not null && IsResult(focused)
            ? FindCaret(focused) is { } owner && MatchesEditor(editor, owner, window)
            : focused is not null && tree.AreSame(editor, focused);
    }

    internal UiaElement? ReadFocused(nint receiver)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        return FindFocused(receiver);
    }

    /// <summary>Waits until focus rests on another control, or until it had enough time to move.</summary>
    internal async Task<bool> WaitForMoveAsync(nint receiver, UiaElement? previous)
    {
        var (focused, _) = await WatchAsync(receiver, HasMoved).ConfigureAwait(false);
        return focused is null || HasMoved(focused);

        bool HasMoved(UiaElement control)
        {
            return previous is null || !tree.AreSame(previous, control);
        }
    }

    /// <summary>Verifies the focus sample that the caller will use for input or selection.</summary>
    internal FocusSample ReadFocused(nint receiver, WindowInfo window, List<FocusOwner> owners, bool follow)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        var focused = FindFocused(receiver);
        if (focused is null && owners.Count > 0)
        {
            throw new ToolException(ToolErrors.ClickRequired);
        }

        if (follow || !owners.Exists(owner => owner.TakesText))
        {
            return new FocusSample(focused);
        }

        return VerifyFocus(focused, window, owners) ?? throw new ToolException(ToolErrors.ClickRequired);
    }

    /// <summary>Identifies the editor that opened after the click settled, before sending the first text.</summary>
    internal FocusOwner? FindOpenedEditor(FocusSample sample)
    {
        if (sample.Editor is { } editor)
        {
            return new FocusOwner(editor);
        }

        if (sample.Focused is not { Role: "ListItem" or "TreeItem" } item)
        {
            return null;
        }

        using var dpi = win32.EnterPerMonitorDpiAwareness();
        var caret = FindCaret(item) ?? throw new ToolException(ToolErrors.ClickRequired);
        return new FocusOwner(caret, new SuggestionPanel(tree, item, null));
    }

    /// <summary>Starts tracking focus at click time so only subsequent input waits for it to settle.</summary>
    internal async Task<List<FocusOwner>> SettleAfterClickAsync(
        PointerTarget target,
        HitTarget hit,
        PriorFocus? previous)
    {
        var (focused, isSettled) = await WatchAsync(hit.Receiver, IsClicked).ConfigureAwait(false);

        var named = target.Locator is UiaControlLocator locator && TargetClassifier.IsEditor(locator.Element)
            ? locator.Element
            : null;

        // A field can highlight a suggestion as soon as it receives focus.
        var highlight = previous?.Editor is not null && focused is not null && IsResult(focused) ? focused : null;
        if (highlight is not null && previous?.Editor is { IsFocusable: true } clicked &&
            FindCaret(highlight) is { } caret &&
            (named is not null
                ? tree.AreSame(named, caret)
                : clicked.AutomationId.Length > 0 && MatchesEditor(clicked, caret, target.Window)))
        {
            return [new FocusOwner(clicked, nativeEditor: caret)];
        }

        if (highlight is not null || MissedField(previous, focused))
        {
            throw new ToolException(ToolErrors.KeyboardTargetUnavailable, "The field did not receive focus.");
        }

        // A mouseup handler may already have placed another field over the one we clicked.
        var field = isSettled ? null : previous?.Editor;

        // An initial coordinate hit can identify the entire document before its tree loads.
        var known = target.Locator is null && focused?.Role == "Document" && !focused.TakesText ? null : focused;
        var native = named is null ? null : tree.Refresh(named);
        return [.. new[] { field, known }.OfType<UiaElement>().Select(Track)];

        FocusOwner Track(UiaElement control)
        {
            var same = native is not null && MatchesEditor(control, native, target.Window);
            return new FocusOwner(control, nativeEditor: same ? native : null);
        }

        bool IsClicked(UiaElement control)
        {
            return control.TakesText && control.GetBounds(target.Window)?.Contains(target.Point) == true;
        }
    }

    /// <summary>Gives the page time to process an edit without adopting any focus change it triggers.</summary>
    internal async Task<List<FocusOwner>> SettleAfterEditAsync(Task<List<FocusOwner>>? previous)
    {
        await Task.Delay(SettleTime, time).ConfigureAwait(false);
        return previous is null ? [] : await previous.ConfigureAwait(false);
    }

    /// <summary>Identifies a new focus owner after navigation or a shortcut.</summary>
    internal async Task<List<FocusOwner>> SettleAfterKeyAsync(
        WindowInfo window,
        nint receiver,
        Task<List<FocusOwner>>? clicked = null,
        FocusOwner? previousPalette = null,
        FocusOwner? activeEditor = null)
    {
        var (focused, _) = await WatchAsync(receiver, _ => true).ConfigureAwait(false);
        var owners = clicked is null ? [] : await clicked.ConfigureAwait(false);
        if (focused is null || owners.Exists(owner => tree.AreSame(owner.Control, focused)))
        {
            return [];
        }

        // Empty results can temporarily return focus to the palette's editor.
        if (previousPalette is not null && MatchesEditor(previousPalette.Control, focused, window))
        {
            return [previousPalette];
        }

        if (IsResult(focused))
        {
            var root = tree.FindPathToWindow(focused).Last();

            // Chromium reports the dropdown item while the original field still receives text.
            if (activeEditor is not null && focused.Role == "ListItem" && IsPopup(root, receiver))
            {
                return [activeEditor, new FocusOwner(focused)];
            }

            if (root.Role == "Document" && FindCaretIn(root) is { } editor)
            {
                return owners.Exists(owner => MatchesCaret(owner, editor, window))
                    ? []
                    : [new FocusOwner(editor, new SuggestionPanel(tree, focused, previousPalette?.Results))];
            }
        }

        return owners.Count > 0 && IsInsideOf(owners, focused) ? [] : [new FocusOwner(focused)];
    }

    /// <summary>Untargeted keys can follow focus when the original control did not accept text.</summary>
    internal bool HasMoved(nint receiver, WindowInfo window, List<FocusOwner> owners, bool mayFollow)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        return owners.Count > 0 && (!mayFollow || owners.Exists(owner => owner.TakesText)) &&
            VerifyFocus(FindFocused(receiver), window, owners) is null;
    }

    /// <summary>Compares a legacy focus owner with an editor reported by native UI Automation.</summary>
    private static bool MatchesEditor(UiaElement owner, UiaElement editor, WindowInfo window)
    {
        return owner.Role == editor.Role && owner.AutomationId == editor.AutomationId && owner.Name == editor.Name &&
            editor.GetBounds(window) is { } bounds && owner.GetBounds(window) == bounds;
    }

    /// <summary>Recognizes editors that a page recreates while the user types.</summary>
    private static bool IsReplacedBy(UiaElement owner, UiaElement focused, WindowInfo window)
    {
        return owner.AutomationId.Length > 0 && owner.AutomationId == focused.AutomationId &&
            owner.Role == focused.Role && !owner.IsFocusable && focused.TakesText &&
            (IsInItsPlace() || IsNamedLikeIt());

        bool IsInItsPlace()
        {
            return owner.GetBounds(window) is { } place &&
                focused.GetBounds(window)?.Contains(place.Center) == true;
        }

        bool IsNamedLikeIt()
        {
            return owner.Name.Length > 0 && focused.Name == owner.Name;
        }
    }

    /// <summary>Finds the focused control, or the dropdown item around it.</summary>
    /// <remarks>
    /// Chromium highlights a dropdown item by reporting focus on the item or on something inside of it. A button or
    /// editor inside of the item is a control of its own.
    /// </remarks>
    private UiaElement? FindFocused(nint receiver)
    {
        var focused = tree.FindFocused(receiver);
        if (focused is null or { Role: "ListItem" or "Document" } || IsControl(focused))
        {
            return focused;
        }

        var path = tree.FindPathToWindow(focused).ToArray();
        return Array.Find(path, part => part.Role == "ListItem" || IsControl(part)) is { Role: "ListItem" } item &&
            IsPopup(path[^1], receiver)
                ? item
                : focused;

        static bool IsControl(UiaElement part)
        {
            return TargetClassifier.IsActionRole(part.Role) || TargetClassifier.IsEditor(part);
        }
    }

    /// <summary>Recognizes a dropdown, which has a window of its own.</summary>
    private bool IsPopup(UiaElement root, nint receiver)
    {
        return root is { Role: "Pane", Window: not 0 } &&
            win32.GetRootAncestor(root.Window) != win32.GetRootAncestor(receiver);
    }

    private bool IsResult(UiaElement control)
    {
        return control.Role is "ListItem" or "TreeItem" or "MenuItem" ||
            (TargetClassifier.IsActionRole(control.Role) && IsHighlighted(control));
    }

    private bool IsHighlighted(UiaElement control)
    {
        return !TargetClassifier.IsEditor(control) &&
            SuggestionPanel.Find(tree.FindPathToWindow(control)) is not null;
    }

    private bool MissedField(PriorFocus? before, UiaElement? focused)
    {
        if (before is null || focused is null)
        {
            return before?.OtherOwner is not null;
        }

        if (before.OtherOwner is { } owner && tree.AreSame(owner, focused))
        {
            return true;
        }

        if (before.Editor is { } field && tree.AreSame(field, focused))
        {
            return false;
        }

        if (before.Editor is { } editor && (editor.Role == "Edit" || editor.TakesText) &&
            TargetClassifier.IsEditor(focused))
        {
            var path = tree.FindPathToWindow(focused).ToArray();
            var openedDialog = before.MayOpenDialog &&
                path.TakeWhile(part => part.Role != "Document").Any(part => part.IsDialog);
            return !openedDialog && !Owns(editor, path);
        }

        // A suggestion opening or closing can change reported focus without moving the caret.
        return before.OtherOwner is not null && (before.Highlighted || IsHighlighted(focused));
    }

    /// <summary>Requires a complete check before treating a dialog as newly opened.</summary>
    private bool HasNoDialog(UiaElement editor, WindowInfo window)
    {
        const int limit = 64;
        var document = tree.FindPathToWindow(editor).Last();
        if (document.Role != "Document" || document.Window == 0)
        {
            return false;
        }

        var complete = true;
        var foundEditor = false;
        var count = 0;
        var controls = tree.Read(document.Window, limit, withValues: false, () => complete = false);
        foreach (var (element, _) in controls)
        {
            if (!complete || ++count > limit || element.IsDialog)
            {
                return false;
            }

            foundEditor = foundEditor || MatchesEditor(editor, element, window);
        }

        return complete && foundEditor;
    }

    private FocusSample? VerifyFocus(UiaElement? focused, WindowInfo window, List<FocusOwner> owners)
    {
        if (focused is null)
        {
            return null;
        }

        var trackedCaret = owners.Exists(owner => owner.Results is not null);
        var editing = owners.Exists(owner => owner.TakesText);
        var action = TargetClassifier.IsActionRole(focused.Role);
        var result = IsResult(focused);
        if (!result && ((trackedCaret && !TargetClassifier.IsEditor(focused)) || (editing && action)))
        {
            return null;
        }

        if (trackedCaret || (editing && result))
        {
            var path = tree.FindPathToWindow(focused).ToArray();
            if (path[^1].Role == "Document")
            {
                var editor = FindCaretIn(path[^1]);
                if (editor is null || (!result && !MatchesEditor(focused, editor, window)))
                {
                    return null;
                }

                var same = owners.Exists(owner => MatchesCaret(owner, editor, window) &&
                    (!result || IsSuggestion(owner, path)));
                return same ? new FocusSample(focused, editor) : null;
            }

            if (trackedCaret || action)
            {
                return null;
            }
        }

        var identified = owners.Exists(owner => tree.AreSame(owner.Control, focused)) ||
            IsInsideOf(owners, focused) || owners.Exists(owner => IsReplacedBy(owner.Control, focused, window));
        return identified || !focused.IsFocusable ? new FocusSample(focused) : null;
    }

    private bool MatchesCaret(FocusOwner owner, UiaElement editor, WindowInfo window)
    {
        var same = owner.NativeEditor is { } native
            ? tree.AreSame(native, editor)
            : owner.Control.AutomationId.Length > 0 && owner.Control.IsFocusable &&
                MatchesEditor(owner.Control, editor, window);
        return same || IsReplacedBy(owner.Control, editor, window);
    }

    /// <summary>Checks whether the reported result belongs to the tracked editor.</summary>
    private bool IsSuggestion(FocusOwner owner, UiaElement[] path)
    {
        if (owner.Results is { } results)
        {
            return results.Recognizes(tree, path);
        }

        var item = path[0];
        return !TargetClassifier.IsActionRole(item.Role) ||
            (SuggestionPanel.Find(path)?.Role == "List" && tree.ControlsSuggestion(owner.Control, item));
    }

    /// <summary>Resolves the editor independently of the control reporting focus.</summary>
    private UiaElement? FindCaret(UiaElement focused)
    {
        var root = tree.FindPathToWindow(focused).Last();
        return root.Role == "Document" ? FindCaretIn(root) : null;
    }

    private UiaElement? FindCaretIn(UiaElement root)
    {
        return tree.FindDocument(root.Window) is { } document && UiaText.FindSelection(document, tree) is { } selection
            ? tree.FindPathToWindow(selection).FirstOrDefault(TargetClassifier.IsEditor)
            : null;
    }

    /// <summary>Waits for two consecutive samples of the same eligible control or the focus timeout.</summary>
    private async Task<(UiaElement? Focused, bool IsSettled)> WatchAsync(
        nint receiver,
        Func<UiaElement, bool> maySettle)
    {
        var started = time.GetTimestamp();
        for (UiaElement? last = null; ;)
        {
            await Task.Delay(SettlePause, time).ConfigureAwait(false);
            using var dpi = win32.EnterPerMonitorDpiAwareness();
            var focused = FindFocused(receiver);
            var isSettled = focused is not null && last is not null &&
                tree.AreSame(last, focused) && maySettle(focused);
            if (isSettled || time.GetElapsedTime(started) >= SettleTime)
            {
                return (focused, isSettled);
            }

            last = focused;
        }
    }

    private UiaElement? FindEditorAt(HitTarget hit, out string? role)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        var clicked = tree.FindAt(hit.Receiver, hit.ScreenPoint);
        role = clicked?.Role;
        if (clicked is null)
        {
            return null;
        }

        var control = tree.FindPathToWindow(clicked).FirstOrDefault(item =>
            TargetClassifier.IsActionRole(item.Role) || TargetClassifier.IsEditor(item));
        if (control is not null && TargetClassifier.IsActionRole(control.Role))
        {
            role = control.Role;
            return null;
        }

        return control;
    }

    private bool IsInsideOf(List<FocusOwner> owners, UiaElement focused)
    {
        var path = tree.FindPathToWindow(focused).ToArray();
        return owners.Exists(owner => Owns(owner.Control, path));
    }

    private bool Owns(UiaElement owner, UiaElement[] path)
    {
        // Counting the document as an owner would accept every field on the page.
        if (owner.Role == "Document")
        {
            return false;
        }

        var parent = owner.Role == "Spinner" ? tree.FindPathToWindow(owner).ElementAtOrDefault(1) : null;
        var whole = parent?.IsDateField == true ? parent : owner;
        return Array.Exists(path, part => tree.AreSame(whole, part));
    }

    /// <summary>Pairs reported focus with the verified editor behind a highlighted suggestion.</summary>
    internal readonly record struct FocusSample(UiaElement? Focused, UiaElement? Caret = null)
    {
        internal UiaElement? Editor => Caret ??
            (Focused is not null && TargetClassifier.IsEditor(Focused) ? Focused : null);

        internal bool CanType(bool lineBreak)
        {
            return Focused is null
                ? !lineBreak
                : !TargetClassifier.IsActionRole(Focused.Role) || (!lineBreak && Caret is not null);
        }
    }

    /// <summary>Captures focus and the intended editor before a click can dismiss the suggestion list.</summary>
    internal sealed record PriorFocus(
        UiaElement? Editor,
        bool MayOpenDialog,
        UiaElement? OtherOwner = null,
        bool Highlighted = false);
}
