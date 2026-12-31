using System.Threading;

namespace Whippoorwill.Abstractions;

/// <summary>Inspects the accessibility tree of a top-level window without activating it.</summary>
public interface IWindowInspector
{
    /// <summary>
    /// Returns controls within the requested traversal limits, or null if accessibility is unavailable.
    /// </summary>
    InspectedControls? InspectControls(
        WindowInfo window,
        InspectionOptions options,
        CancellationToken cancellationToken);
}
