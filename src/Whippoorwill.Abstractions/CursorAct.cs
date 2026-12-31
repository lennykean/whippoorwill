namespace Whippoorwill.Abstractions;

/// <summary>Animation synchronized with a single input gesture.</summary>
/// <param name="Name">Action label displayed beside the cursor.</param>
/// <param name="Click">Click count and timing for the cursor strokes.</param>
/// <param name="Pull">Drag offset from the starting point in pixels.</param>
public sealed record CursorAct(string Name, PointerClick? Click = null, PixelPoint? Pull = null);
