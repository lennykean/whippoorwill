using System;
using System.Threading;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

/// <summary>Edits native text controls directly, without sending individual keystrokes.</summary>
internal sealed class NativeEditInput(IWin32Platform win32, WindowHitTester hitTester)
{
    internal bool IsEdit(nint control)
    {
        return TargetClassifier.IsStandardEdit(win32.GetClassName(control));
    }

    internal void EnsureWritable(nint edit)
    {
        if (win32.IsEditProtectedOrReadOnly(edit))
        {
            throw new ToolException(ToolErrors.UnsupportedInput, "The field is read-only or holds a password.");
        }
    }

    internal void ReplaceSelection(KeyboardTarget target, string text, CancellationToken cancellationToken)
    {
        var edit = target.Receiver;
        text = text.ReplaceLineEndings("\r\n");
        EnsureWritable(edit);
        EnsureRoom(edit, text, replacesAll: false);
        EnsureAvailable(target, cancellationToken);
        EnsureAnswered(win32.TryReplaceEditSelection(edit, text));
    }

    internal void SelectAll(KeyboardTarget target, CancellationToken cancellationToken)
    {
        EnsureAvailable(target, cancellationToken);
        EnsureAnswered(win32.TrySelectAllEdit(target.Receiver));
    }

    internal void Undo(KeyboardTarget target, CancellationToken cancellationToken)
    {
        var edit = target.Receiver;
        EnsureWritable(edit);
        switch (win32.CanUndoEdit(edit))
        {
            case null:
                throw new ToolException(ToolErrors.WindowUnresponsive);
            case false:
                throw new ToolException(ToolErrors.UnsupportedAction, "There is nothing to undo.");
        }

        EnsureAvailable(target, cancellationToken);
        EnsureAnswered(win32.TryUndoEdit(edit));
    }

    internal string ReadSelection(nint edit)
    {
        if (win32.IsEditPassword(edit))
        {
            throw new ToolException(ToolErrors.UnsupportedInput, "The field holds a password.");
        }

        return ReadRange(edit).Text;
    }

    internal void CutSelection(KeyboardTarget target, Action<string> save, CancellationToken cancellationToken)
    {
        var edit = target.Receiver;
        EnsureWritable(edit);
        var selection = ReadRange(edit);
        EnsureAvailable(target, cancellationToken);
        save(selection.Text);

        // Saving can block long enough for the selection to change.
        EnsureAvailable(target, cancellationToken);
        if (win32.IsEditProtectedOrReadOnly(edit) || ReadRange(edit) != selection)
        {
            throw new ToolException(ToolErrors.WindowChanged, "The selection changed.");
        }

        EnsureAvailable(target, cancellationToken);
        EnsureAnswered(win32.TryReplaceEditSelection(edit, string.Empty));
    }

    /// <summary>Replaces the entire field through edit messages to avoid UI Automation activation.</summary>
    internal void SetValue(PointerTarget target, HitTarget hit, string value, CancellationToken cancellationToken)
    {
        hitTester.EnsureStillThere(target, hit, cancellationToken);
        if (!TargetClassifier.IsStandardEdit(hit.ClassName) || !HasBounds(hit, target))
        {
            throw new ToolException(ToolErrors.UnsupportedValue, "Only native edit controls take a value.");
        }

        EnsureWritable(hit.Receiver);
        value = value.ReplaceLineEndings("\r\n");
        EnsureRoom(hit.Receiver, value, replacesAll: true);

        hitTester.EnsureStillThere(target, hit, cancellationToken);
        EnsureAnswered(win32.TrySelectAllEdit(hit.Receiver));

        // A selection change here would turn a replacement into an insertion.
        EnsureAnswered(!win32.IsEditProtectedOrReadOnly(hit.Receiver) &&
            win32.IsAllSelectedInEdit(hit.Receiver) &&
            IsAvailable(target.Window, hit.Receiver) &&
            !cancellationToken.IsCancellationRequested &&
            (target.Window.Foreground || !win32.IsInFront(target.Window.Handle)));
        EnsureAnswered(win32.TryReplaceEditSelection(hit.Receiver, value));
    }

    /// <summary>Treats a timeout as partial input because the control may already have applied the edit.</summary>
    private static void EnsureAnswered(bool answered)
    {
        if (!answered)
        {
            throw new ToolException(ToolErrors.PartialInput);
        }
    }

    private bool IsAvailable(WindowInfo window, nint edit)
    {
        return win32.IsKeyboardReceiver(window, edit) && IsEdit(edit);
    }

    private void EnsureAvailable(KeyboardTarget target, CancellationToken cancellationToken)
    {
        if (!IsAvailable(target.Window, target.Receiver))
        {
            throw new ToolException(ToolErrors.KeyboardTargetUnavailable);
        }

        win32.EnsureInputAllowed(target.Window, cancellationToken);
    }

    private void EnsureRoom(nint edit, string text, bool replacesAll)
    {
        if (!win32.HasEditRoomFor(edit, text.Length, replacesAll))
        {
            throw new ToolException(ToolErrors.InvalidText, "The field has no room for this text.");
        }
    }

    private EditSelection ReadRange(nint edit)
    {
        var selection = win32.ReadEditSelection(edit) ??
            throw new ToolException(ToolErrors.KeyboardTargetUnavailable);
        return selection.Text.Length > 0 ? selection : throw new ToolException(ToolErrors.SelectionEmpty);
    }

    private bool HasBounds(HitTarget hit, PointerTarget target)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        var (window, place) = (target.Window, target.Place);
        return win32.GetWindowBounds(hit.Receiver) ==
            place with { X = window.Left + place.X, Y = window.Top + place.Y };
    }
}
