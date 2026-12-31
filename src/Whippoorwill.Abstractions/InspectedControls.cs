using System.Collections.Generic;

namespace Whippoorwill.Abstractions;

/// <summary>Accessibility tree in traversal order, with the limits applied during inspection.</summary>
/// <param name="Controls">Inspected nodes, including their depth in the tree.</param>
/// <param name="IsCutOff">Whether traversal reached the control limit with more nodes remaining.</param>
/// <param name="IsVisibleOnly">Whether the provider was asked for visible controls only.</param>
public sealed record InspectedControls(
    IReadOnlyList<ControlInfo> Controls,
    bool IsCutOff = false,
    bool IsVisibleOnly = false);
