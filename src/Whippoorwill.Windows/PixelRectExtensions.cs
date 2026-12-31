using System;
using System.Collections.Generic;
using System.Linq;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Windows;

internal static class PixelRectExtensions
{
    /// <summary>Checks whether the rectangles collectively cover every pixel of the target.</summary>
    internal static bool Cover(this IEnumerable<PixelRect> covers, PixelRect target)
    {
        var open = new List<PixelRect> { target };
        foreach (var cover in covers)
        {
            open = [.. open.SelectMany(rest => Subtract(rest, cover))];
            if (open.Count == 0)
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<PixelRect> Subtract(PixelRect from, PixelRect cover)
    {
        var top = Math.Clamp(cover.Y, from.Y, from.Bottom);
        var bottom = Math.Clamp(cover.Bottom, top, from.Bottom);
        var left = Math.Clamp(cover.X, from.X, from.Right);
        var right = Math.Clamp(cover.Right, left, from.Right);
        PixelRect[] rests =
        [
            new(from.X, from.Y, from.Width, top - from.Y),
            new(from.X, bottom, from.Width, from.Bottom - bottom),
            new(from.X, top, left - from.X, bottom - top),
            new(right, top, from.Right - right, bottom - top)
        ];
        return rests.Where(rest => rest is { Width: > 0, Height: > 0 });
    }
}
