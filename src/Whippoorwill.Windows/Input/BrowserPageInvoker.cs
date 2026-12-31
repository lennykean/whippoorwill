using System;
using System.Linq;
using System.Threading;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

/// <summary>Invokes Chromium page controls directly when a posted press could move focus.</summary>
internal sealed class BrowserPageInvoker(
    IWin32Platform win32,
    UiaTree tree,
    Win32Thumbnail thumbnail,
    WindowHitTester hitTester)
{
    internal PageSelection? Click(
        PointerTarget target,
        HitTarget hit,
        PointerClick click,
        CancellationToken cancellationToken)
    {
        // Even a button release can open a menu that consumes the user's next key.
        if (click.Button == PointerButton.Right)
        {
            throw new ToolException(
                ToolErrors.WindowUnavailable,
                "A right-click here could intercept typing in the other browser window. Wait until it is no longer " +
                "in front.");
        }

        if (click is not { Button: PointerButton.Left, Count: 1 or 3, Modifiers: PointerModifiers.None } ||
            FindPage(target, hit) is not { } page)
        {
            throw Unavailable();
        }

        if (page.Control.Role == "Edit" && FindNative(target, hit, page) is { Control: { } field })
        {
            if (click.ForTyping && (!field.IsSingleLine || field.CurrentValue != string.Empty))
            {
                throw NeedsSelection();
            }

            hitTester.EnsureStillThere(target, hit, cancellationToken);
            PixelPoint? caret = click.Count == 3 ? null : hit.ScreenPoint;
            var beforeInput = BeforeInput(target.Window, cancellationToken);
            var range = UiaText.TrySelect(field, beforeInput, caret, caret) ?? throw Unavailable();
            return new PageSelection(target, hit.Receiver, field, range);
        }

        // Invoke targets the center. An off-center hit may belong to a child of the group.
        var control = page.Control;
        if (click.ForTyping || click.Count != 1 || control.Role is not ("Button" or "Hyperlink" or "Group") ||
            (control.Role == "Group" && (control.AutomationId.Length == 0 ||
                Math.Abs(page.Bounds.Center.X - target.Point.X) > 2 ||
                Math.Abs(page.Bounds.Center.Y - target.Point.Y) > 2)))
        {
            throw Unavailable();
        }

        if (target.Locator is UiaControlLocator locator)
        {
            locator.EnsureSameControl(control);
        }

        hitTester.EnsureStillThere(target, hit, cancellationToken);
        return control.TryInvoke(BeforeInput(target.Window, cancellationToken)) ? null : throw Unavailable();
    }

    /// <summary>Resolves the drag endpoints and returns a release action that rechecks both.</summary>
    internal Func<PageSelection?> PrepareDrag(
        PointerTarget from,
        PointerTarget to,
        HitTarget hit,
        HitTarget end,
        CancellationToken cancellationToken)
    {
        var first = FindNative(from, hit) ?? throw Unavailable();
        var last = FindNative(to, end) ?? throw Unavailable();
        var role = first.Control.Role;
        if (role != last.Control.Role || !tree.AreSame(first.Document, last.Document) ||
            (role != "Text" && !tree.AreSame(first.Control, last.Control)))
        {
            throw Unavailable();
        }

        return () =>
        {
            if (FindNative(from, hit) is not { } current || FindNative(to, end) is not { } final ||
                !tree.AreSame(first.Control, current.Control) || !tree.AreSame(last.Control, final.Control) ||
                first.Bounds != current.Bounds || last.Bounds != final.Bounds)
            {
                throw new ToolException(ToolErrors.WindowChanged);
            }

            hitTester.EnsureStillThere(from, hit, cancellationToken);
            hitTester.EnsureStillThere(to, end, cancellationToken);
            var beforeInput = BeforeInput(from.Window, cancellationToken);
            if (role == "Slider")
            {
                MoveSlider(current, to.Point, beforeInput);
                return null;
            }

            var owner = role == "Edit" ? current.Control : current.Document;
            var range = UiaText.TrySelect(owner, beforeInput, hit.ScreenPoint, end.ScreenPoint) ?? throw Unavailable();
            return new PageSelection(from, hit.Receiver, owner, range);
        };
    }

    internal bool IsCurrent(PageSelection selection, CancellationToken cancellationToken)
    {
        var hit = hitTester.FindReceiver(selection.Field);
        if (FindNative(selection.Field, hit) is not { } current ||
            !selection.Matches(hit, current.Control.Role == "Text" ? current.Document : current.Control, tree))
        {
            return false;
        }

        hitTester.EnsureStillThere(selection.Field, hit, cancellationToken);
        return true;
    }

    internal PageSelection SelectAll(PageSelection selection, CancellationToken cancellationToken)
    {
        if (!IsCurrent(selection, cancellationToken))
        {
            throw new ToolException(ToolErrors.WindowChanged);
        }

        var beforeInput = BeforeInput(selection.Window, cancellationToken);
        var range = UiaText.TrySelect(selection.Element, beforeInput) ?? throw Unavailable();
        return selection with { Range = range };
    }

    internal void SetText(
        PointerTarget target,
        string value,
        PageSelection? selection,
        CancellationToken cancellationToken)
    {
        // Two fresh hits can agree on a different field that replaced the original.
        if (selection is null && target.Locator is not UiaControlLocator { Element.Role: "Edit" })
        {
            throw new ToolException(ToolErrors.UnsupportedValue, "The original web field cannot be identified.");
        }

        var hit = hitTester.FindReceiver(target);
        if (FindNative(target, hit) is not { Control: { Role: "Edit", IsSingleLine: true } field } ||
            value.Any(char.IsControl))
        {
            throw new ToolException(ToolErrors.UnsupportedValue, "This needs a single-line web text field.");
        }

        hitTester.EnsureStillThere(target, hit, cancellationToken);

        // ValuePattern overwrites the whole field, including any unselected text.
        string? expected = null;
        if (selection is not null)
        {
            if (!selection.Matches(hit, field, tree))
            {
                throw new ToolException(ToolErrors.WindowChanged);
            }

            expected = UiaText.ReadField(field);
            if (selection.Range?.SelectedValue is { } original && original != expected)
            {
                throw new ToolException(ToolErrors.WindowChanged);
            }

            if (expected is null)
            {
                throw NeedsSelection();
            }
        }

        if (!field.TrySetText(value, CheckReplacement))
        {
            throw new ToolException(ToolErrors.UnsupportedValue, "The field changed or cannot be edited.");
        }

        void CheckReplacement()
        {
            // A page can collapse the selection while the value provider answers.
            if (expected is not null && (UiaText.ReadField(field) != expected ||
                (expected.Length > 0 && selection?.ReadSelection(expected.Length + 1) != expected)))
            {
                throw NeedsSelection();
            }

            win32.EnsureInputAllowed(target.Window, cancellationToken);
        }
    }

    private static ToolException NeedsSelection()
    {
        return new ToolException(
            ToolErrors.UnsupportedInput,
            "Only an empty or fully selected single-line field can take text without focus.");
    }

    private static ToolException Unavailable()
    {
        return new ToolException(
            ToolErrors.WindowUnavailable, "Another window of this app is in front. This action could take focus.");
    }

    private static void MoveSlider(PageControl slider, PixelPoint end, Action beforeInput)
    {
        var bounds = slider.Bounds;
        if (!slider.Control.IsHorizontal || bounds.Width <= bounds.Height ||
            UiaText.IsRightToLeft(slider.Document, slider.Control) is not { } reversed)
        {
            throw Unavailable();
        }

        // Web sliders expose the track bounds but not the size of a custom thumb.
        var fraction = (end.X - bounds.X) / (double)(bounds.Width - 1);
        if (!slider.Control.TrySetRange(reversed ? 1 - fraction : fraction, beforeInput))
        {
            throw Unavailable();
        }
    }

    /// <summary>Rechecks cancellation and foreground state after potentially blocking provider calls.</summary>
    private Action BeforeInput(WindowInfo window, CancellationToken cancellationToken)
    {
        return () => win32.EnsureInputAllowed(window, cancellationToken);
    }

    private PageControl? FindPage(PointerTarget target, HitTarget hit)
    {
        var window = target.Window;
        if (!TargetClassifier.IsChromiumWindow(window.ClassName) || !tree.CanInvokeWithoutFocus)
        {
            return null;
        }

        using var dpi = win32.EnterPerMonitorDpiAwareness();
        if (FindPath(window, hit.ScreenPoint) is not { } path)
        {
            return null;
        }

        // A hit on a button or link can resolve to its text child.
        var control = path[0].Role == "Text" ? path[1] : path[0];
        return !control.IsPassword && control.IsEnabled && !control.IsOffscreen &&
            control.GetBounds(window) is { } bounds && bounds.Contains(target.Point)
                ? new PageControl(path[^1], control, bounds)
                : null;
    }

    /// <summary>Wakes the document, then resolves a hit on it up to the window.</summary>
    private UiaElement[]? FindPath(WindowInfo window, PixelPoint screenPoint)
    {
        // Chromium parks the document of a covered page under a hidden window, and returns it with a delay.
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (attempt > 0)
            {
                Thread.Sleep(50);
            }

            thumbnail.RequestFrame(window);
            if (tree.FindAt(window.Handle, screenPoint) is not { } found)
            {
                return null;
            }

            var path = tree.FindPathToWindow(found).Take(32).ToArray();
            if (path.Length < 2 || path[^1].Role != "Document")
            {
                return null;
            }

            if (win32.GetRootAncestor(path[^1].Window) == window.Handle)
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>Matches a legacy hit to the native UIA provider. Legacy selection can steal focus.</summary>
    private PageControl? FindNative(PointerTarget target, HitTarget hit, PageControl? page = null)
    {
        page ??= FindPage(target, hit);
        if (page is null)
        {
            return null;
        }

        using var dpi = win32.EnterPerMonitorDpiAwareness();
        var document = tree.FindDocument(page.Document.Window);
        if (document is not { AutomationId: "RootWebArea" } ||
            UiaText.FindAt(document, hit.ScreenPoint, tree) is not { } control ||
            control.Role is not ("Edit" or "Slider" or "Text") ||
            control.IsPassword || control.IsOffscreen || !control.IsEnabled ||
            control.GetBounds(target.Window) is not { } bounds || !bounds.Contains(target.Point) ||
            (target.Locator is UiaControlLocator locator && !tree.AreSame(locator.Element, control)))
        {
            return null;
        }

        // RangeFromPoint can return a neighboring character, so verify it against the window hit.
        var matches = control.Role == "Text"
            ? page.Control.Role is "Group" or "Document" && page.Bounds.Contains(bounds)
            : control.Role == page.Control.Role && bounds == page.Bounds &&
                control.AutomationId == page.Control.AutomationId;
        if (!matches)
        {
            return null;
        }

        // A page inside of another page has its own document, and only that one reports the selection of its text.
        var owner = tree.FindPathToWindow(control).FirstOrDefault(part => part.Role == "Document") ?? document;
        return new PageControl(owner, control, bounds);
    }

    private sealed record PageControl(UiaElement Document, UiaElement Control, PixelRect Bounds);
}
