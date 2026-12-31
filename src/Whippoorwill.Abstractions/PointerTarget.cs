namespace Whippoorwill.Abstractions;

/// <summary>Client-relative input destination and the window state used to resolve it.</summary>
/// <param name="Window">Window at the time of targeting.</param>
/// <param name="Place">Bounds of the control or a single pixel.</param>
/// <param name="Locator">Optional control identity for rechecking the destination before dispatch.</param>
public sealed record PointerTarget(WindowInfo Window, PixelRect Place, IControlLocator? Locator = null)
{
    /// <summary>Targets a single client pixel without a control locator.</summary>
    public PointerTarget(WindowInfo window, PixelPoint point)
        : this(window, new PixelRect(point.X, point.Y, 1, 1))
    {
    }

    /// <summary>Gets the observed control role, including when only the position can be reused.</summary>
    public string? Role { get; init; }

    /// <summary>Center of the target in client pixels.</summary>
    public PixelPoint Point => Place.Center;

    /// <summary>Checks the control's bounds. A point alone has no identity to verify.</summary>
    public bool IsStillThere()
    {
        return Locator is null || Locator.Locate(Window) == Place;
    }
}
