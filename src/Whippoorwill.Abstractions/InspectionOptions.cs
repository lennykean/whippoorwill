namespace Whippoorwill.Abstractions;

/// <summary>Limits on accessibility traversal and returned text.</summary>
/// <param name="MaxControls">Maximum number of controls to return after visibility filtering.</param>
/// <param name="MaxDepth">Deepest level to return, starting at zero for the window.</param>
/// <param name="TextLimit">Characters retained per name or value before a truncation marker.</param>
/// <param name="IncludeHidden">Include offscreen controls when available.</param>
public sealed record InspectionOptions(int MaxControls, int MaxDepth, int TextLimit, bool IncludeHidden);
