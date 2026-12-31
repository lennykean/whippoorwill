namespace Whippoorwill.Abstractions;

/// <summary>The unencoded pixels of a window's client area.</summary>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
/// <param name="Pixels">Rows from top to bottom, four bytes per pixel: blue, green, red, and one unused byte.</param>
public sealed record WindowImage(int Width, int Height, byte[] Pixels);
