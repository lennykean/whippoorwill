using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

/// <summary>Resolves input coordinates and checks that the underlying observation is still valid.</summary>
internal sealed class TargetResolver(WindowResolver windows, FrameStore frames, InputGate inputs)
{
    internal PointerTarget Resolve(PlaceRequest place)
    {
        return Resolve(place, out _);
    }

    internal PointerTarget Resolve(PlaceRequest place, out TextTarget? previous)
    {
        var (window, view) = ResolveWindow(place, usesCoordinates: place.ElementIndex is null);
        previous = inputs.FindTextTarget(window);
        inputs.ForgetTextTarget(window);
        return ResolvePlace(window, view, place);
    }

    internal (PointerTarget From, PointerTarget To) Resolve(PlaceRequest from, PlaceRequest to)
    {
        var (window, view) = ResolveWindow(from, usesCoordinates: from.ElementIndex is null || to.ElementIndex is null);
        inputs.ForgetTextTarget(window);
        return (ResolvePlace(window, view, from), ResolvePlace(window, view, to));
    }

    /// <summary>Identifies the target window before the call acquires its turn.</summary>
    internal nint? FindWindow(long? id, string? screenshotId, string? app)
    {
        if (id is { } handle)
        {
            return (nint)handle;
        }

        if (screenshotId is not null)
        {
            return frames.FindPicture(screenshotId)?.Frame.Window.Handle;
        }

        return app is not null && windows.FindByApp(app) is [var only] ? only.Handle : null;
    }

    private static PixelPoint ResolvePoint(WindowInfo window, RegionView? view, double? x, double? y, string? cell)
    {
        if (view is not null)
        {
            return view.ResolveTarget(cell, x, y) ??
                throw new ToolException(ToolErrors.InvalidPlace, "The picture has no such cell or point.");
        }

        if (cell is not null || x is not { } left || y is not { } top)
        {
            throw new ToolException(
                ToolErrors.InvalidPlace, "Pass an element_index, or x and y, or a cell with its screenshot_id.");
        }

        return left >= 0 && top >= 0 && left < window.Width && top < window.Height
            ? new PixelPoint((int)left, (int)top)
            : throw new ToolException(
                ToolErrors.OutsideWindow, $"The window is {window.Width}x{window.Height}. Its corner is 0,0.");
    }

    private static PointerTarget Aim(WindowInfo window, PixelRect? place, IControlLocator? locator = null)
    {
        if (place is not { } bounds)
        {
            throw new ToolException(ToolErrors.ElementUnavailable);
        }

        return window.Area.Contains(bounds.Center)
            ? new PointerTarget(window, bounds, locator)
            : throw new ToolException(
                ToolErrors.OutsideWindow,
                bounds.Center.Y < 0
                    ? "This is not in the window's content. Use the tool menu for a menu bar."
                    : "The control is out of view. Scroll to it first.");
    }

    private PointerTarget ResolvePlace(WindowInfo window, RegionView? view, PlaceRequest place)
    {
        return place.ElementIndex is { } index
            ? ResolveControl(window, index)
            : new PointerTarget(window, ResolvePoint(window, view, place.X, place.Y, place.Cell));
    }

    private PointerTarget ResolveControl(WindowInfo window, int index)
    {
        var look = frames.FindLook(window) ?? throw new ToolException(ToolErrors.ObservationRequired);
        var (place, locator, role) = look.Find(index);
        if (locator is not null)
        {
            return Aim(window, locator.Locate(window), locator) with { Role = role };
        }

        // A position alone cannot identify the same control after input.
        if (look.InputCount != inputs.Count(window.Handle))
        {
            throw new ToolException(ToolErrors.ObservationRequired);
        }

        return look.Window with { Foreground = window.Foreground } == window
            ? Aim(window, place) with { Role = role }
            : throw new ToolException(ToolErrors.WindowChanged);
    }

    private (WindowInfo Window, RegionView? View) ResolveWindow(PlaceRequest place, bool usesCoordinates)
    {
        // Both drag endpoints share the picture, even when the start is a control.
        if (place.ScreenshotId is not { } id || (!usesCoordinates && place.Window is not null))
        {
            return (windows.ResolveForInput(place.Window), null);
        }

        if (frames.FindPicture(id) is not var (frame, view) || !inputs.IsUsable(frame))
        {
            throw new ToolException(ToolErrors.StaleScreenshot);
        }

        var window = windows.ResolveForInput(place.Window ?? frame.Window.Handle);

        // Earlier steps in this batch may have changed the window title.
        var title = inputs.IsLastFromThisBatch(window.Handle) ? window.Title : frame.Window.Title;
        return frame.Window with { Title = title, Foreground = window.Foreground } == window
            ? (window, view)
            : throw new ToolException(ToolErrors.WindowChanged);
    }
}
