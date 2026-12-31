namespace Whippoorwill.Abstractions;

/// <summary>Tracks the identity of an inspected control across layout changes.</summary>
public interface IControlLocator
{
    /// <summary>Rechecks the control and returns its current client bounds.</summary>
    /// <returns>Null if the control disappeared, changed identity, became disabled or moved offscreen.</returns>
    PixelRect? Locate(WindowInfo window);

    /// <summary>Compares control identity across inspections, independently of position.</summary>
    bool FindsSameAs(IControlLocator other);
}
