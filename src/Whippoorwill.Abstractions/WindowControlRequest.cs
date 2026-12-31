namespace Whippoorwill.Abstractions;

/// <summary>Describes a non-activating window state or outer-bounds change.</summary>
/// <param name="State">Optional window state or z-order action.</param>
/// <param name="Left">Optional outer window left coordinate in physical screen pixels.</param>
/// <param name="Top">Optional outer window top coordinate in physical screen pixels.</param>
/// <param name="Width">Optional outer window width in physical pixels.</param>
/// <param name="Height">Optional outer window height in physical pixels.</param>
public sealed record WindowControlRequest(
    WindowStateAction? State,
    int? Left,
    int? Top,
    int? Width,
    int? Height)
{
    /// <summary>Whether the caller requested a move or resize.</summary>
    public bool HasBounds => Left is not null || Top is not null || Width is not null || Height is not null;
}
