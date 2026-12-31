namespace Whippoorwill.Abstractions;

/// <summary>A rectangle in physical pixels with exclusive right and bottom edges.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    /// <summary>Gets the exclusive right edge.</summary>
    public int Right => X + Width;

    /// <summary>Gets the exclusive bottom edge.</summary>
    public int Bottom => Y + Height;

    /// <summary>Center pixel, favoring the right and bottom when dimensions are even.</summary>
    public PixelPoint Center => new(X + (Width / 2), Y + (Height / 2));

    /// <summary>Checks point containment, excluding the right and bottom edges.</summary>
    public bool Contains(PixelPoint point)
    {
        return point.X >= X && point.Y >= Y && point.X < (long)X + Width && point.Y < (long)Y + Height;
    }

    /// <summary>Checks full containment of a nonempty rectangle.</summary>
    public bool Contains(PixelRect other)
    {
        return other.Width > 0 && other.Height > 0 && other.X >= X && other.Y >= Y &&
            (long)other.X + other.Width <= (long)X + Width &&
            (long)other.Y + other.Height <= (long)Y + Height;
    }
}
