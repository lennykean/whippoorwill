using System.Collections.Generic;
using System.Linq;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows.Input;

using static Windows.Win32.UI.Accessibility.NavigateDirection;

namespace Whippoorwill.Windows;

/// <summary>Tracks one UI Automation element without rescanning the window's control tree.</summary>
internal sealed class UiaControlLocator(
    UiaTree tree,
    IWin32Platform win32,
    WindowHitTester hitTester,
    UiaElement element) : IControlLocator
{
    internal UiaElement Element => element;

    public PixelRect? Locate(WindowInfo window)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        if (tree.Refresh(element) is not { IsEnabled: true, IsOffscreen: false } found ||
            found.GetBounds(window) is not { } bounds || !IsReachable(window, bounds.Center))
        {
            return null;
        }

        EnsureNothingOfTheBrowserIsOver(window, bounds);

        // Recheck the name last to catch rows recycled during the lookup.
        return tree.Refresh(element) is { } current && current.Role == element.Role && current.Name == element.Name &&
            IsUpToDate(window, bounds)
                ? bounds
                : null;
    }

    public bool FindsSameAs(IControlLocator other)
    {
        return other is UiaControlLocator locator && tree.AreSame(element, locator.Element);
    }

    /// <summary>Checks control identity across Chromium's native and legacy accessibility providers.</summary>
    internal void EnsureSameControl(UiaElement hit)
    {
        if (element.Role != hit.Role || element.Name != hit.Name || element.AutomationId != hit.AutomationId)
        {
            throw new ToolException(ToolErrors.Covered, "A different control is at the requested point.");
        }
    }

    /// <summary>Matches a date field or one of its parts to the legacy date control.</summary>
    internal bool MatchesDate(UiaElement hit, WindowInfo window)
    {
        if (!hit.IsDateField)
        {
            return false;
        }

        var field = element.Role == "Spinner" ? tree.Move(element, NavigateDirection_Parent) : tree.Refresh(element);
        return field is { Role: "Edit" } && field.Name == hit.Name && field.AutomationId == hit.AutomationId &&
            field.GetBounds(window) is { } bounds && hit.GetBounds(window) == bounds;
    }

    /// <summary>Checks neighboring rows for a recycled list item whose old name and bounds still match.</summary>
    private bool IsUpToDate(WindowInfo window, PixelRect bounds)
    {
        return element.Window != 0 || FindCurrent().Any(current =>
            current is not null && current.Name == element.Name && current.GetBounds(window) == bounds);

        IEnumerable<UiaElement?> FindCurrent()
        {
            yield return tree.Move(element, NavigateDirection_PreviousSibling) is { } previous
                ? tree.Move(previous, NavigateDirection_NextSibling)
                : null;
            yield return tree.Move(element, NavigateDirection_NextSibling) is { } next
                ? tree.Move(next, NavigateDirection_PreviousSibling)
                : null;

            var parent = tree.Move(element, NavigateDirection_Parent);
            yield return parent is null ? null : tree.Move(parent, NavigateDirection_FirstChild);
            yield return parent is null ? null : tree.Move(parent, NavigateDirection_LastChild);
        }
    }

    /// <summary>Rejects a different browser control covering the requested point.</summary>
    private void EnsureNothingOfTheBrowserIsOver(WindowInfo window, PixelRect bounds)
    {
        var screen = new PixelPoint(window.Left + bounds.Center.X, window.Top + bounds.Center.Y);
        if (!TargetClassifier.IsChromiumClass(window.ClassName) || element.Role == "Pane" ||
            tree.FindAt(window.Handle, screen) is not { } top ||
            top.GetBounds(window) is not { } place ||
            !place.Contains(bounds.Center) || place.Contains(window.Area))
        {
            return;
        }

        var path = tree.FindPathToWindow(top).Take(32).ToArray();
        if (IsInputControl(element) &&
            path.FirstOrDefault(part => part.Role == "ListItem" || IsInputControl(part)) is { } hit &&
            !IsRowAround(hit))
        {
            // A native date editor can resolve to one of its spinners in the legacy tree.
            if (element.Role == "Edit" && hit.Role == "Spinner" && path.Any(part => MatchesDate(part, window)))
            {
                return;
            }

            EnsureSameControl(hit);
        }

        if (path.Any(control => control.GetBounds(window) == bounds))
        {
            return;
        }

        // An icon inside a field can belong to the field. Browser chrome has a separate document.
        var isCovered = FindPages(element).FirstOrDefault() is { } page
            ? !FindPages(top).Contains(page) && !IsAround(place)
            : !bounds.Contains(place) && IsApart(top);
        if (isCovered)
        {
            // Report a separately addressable popup when possible.
            hitTester.FindReceiver(new PointerTarget(window, bounds.Center));
            throw new ToolException(
                ToolErrors.Covered,
                "Something of the browser itself covers this place, such as the suggestions of the address bar. " +
                "Choose one, or click the address bar and press Escape. Then look again.");
        }

        static bool IsInputControl(UiaElement control)
        {
            return TargetClassifier.IsEditor(control) || TargetClassifier.IsActionRole(control.Role);
        }

        // Empty panes over toolbar buttons inherit their context from the nearest non-pane ancestor.
        bool IsApart(UiaElement other)
        {
            var nearest = tree.FindPathToWindow(other).FirstOrDefault(control => control.Role != "Pane");
            return nearest?.GetBounds(window) is { } around && !IsAround(around);
        }

        // A suggestion can lie over a control, but a control can also be a part of a list item.
        bool IsRowAround(UiaElement hit)
        {
            return hit.Role == "ListItem" && hit.GetBounds(window) is { } row && IsAround(row);
        }

        bool IsAround(PixelRect outer)
        {
            return tree.FindPathToWindow(element).Any(control => control.GetBounds(window) == outer);
        }

        // Pages can be nested. The two providers can round document bounds differently on scaled displays.
        IEnumerable<string?> FindPages(UiaElement start)
        {
            return tree.FindPathToWindow(start).Where(control => control.Role == "Document")
                .Select(control => control.Address);
        }
    }

    /// <summary>Detects WinForms controls that still report visibility after scrolling out of their panel.</summary>
    private bool IsReachable(WindowInfo window, PixelPoint point)
    {
        var owner = FindOwnerWindow();
        if (owner == window.Handle || !win32.IsWindowVisible(owner))
        {
            return owner == window.Handle;
        }

        var receiver = hitTester.FindReceiver(new PointerTarget(window, point)).Receiver;
        return receiver == owner || win32.IsChildWindow(owner, receiver) || win32.IsChildWindow(receiver, owner);
    }

    private nint FindOwnerWindow()
    {
        return tree.FindPathToWindow(element).Last().Window;
    }
}
