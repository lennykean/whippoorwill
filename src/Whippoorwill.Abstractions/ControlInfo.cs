namespace Whippoorwill.Abstractions;

/// <summary>One node from an accessibility inspection.</summary>
/// <param name="Index">Element number within the inspection.</param>
/// <param name="Depth">Depth in the accessibility tree.</param>
/// <param name="Role">UI Automation control type.</param>
/// <param name="Name">Accessible name, subject to the inspection's text limit.</param>
/// <param name="AutomationId">Provider-assigned automation identifier.</param>
/// <param name="Enabled">Whether the provider reports the control as enabled.</param>
/// <param name="Offscreen">Whether the provider reports the control as out of view.</param>
/// <param name="Bounds">Client-relative bounds in physical pixels, if available.</param>
/// <param name="ToggleState">On, Off or Indeterminate for controls that expose a toggle.</param>
/// <param name="Value">Text value when requested and available.</param>
/// <param name="Locator">Reusable identity, or null when only the position is known.</param>
/// <param name="Selected">Selection state of an item such as a tab or radio button.</param>
public sealed record ControlInfo(
    int Index,
    int Depth,
    string Role,
    string Name,
    string AutomationId,
    bool Enabled,
    bool Offscreen,
    PixelRect? Bounds,
    string? ToggleState,
    string? Value,
    IControlLocator? Locator,
    bool Selected = false);
