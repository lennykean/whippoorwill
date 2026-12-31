using System;
using System.Linq;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

internal static class WindowImageExtensions
{
    internal static bool Matches(this WindowImage image, WindowImage other, PixelRect? region)
    {
        if (image.Width != other.Width || image.Height != other.Height)
        {
            return false;
        }

        var area = region ?? new PixelRect(0, 0, image.Width, image.Height);
        for (var y = area.Y; y < area.Bottom; y++)
        {
            var row = image.GetRow(area, y);
            if (!image.Pixels.AsSpan(row).SequenceEqual(other.Pixels.AsSpan(row)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Copies a region from an equally sized image, preserving all other pixels.</summary>
    internal static WindowImage WithRegion(this WindowImage image, WindowImage source, PixelRect region)
    {
        var pixels = image.Pixels.ToArray();
        for (var y = region.Y; y < region.Bottom; y++)
        {
            var row = image.GetRow(region, y);
            source.Pixels.AsSpan(row).CopyTo(pixels.AsSpan(row));
        }

        return image with { Pixels = pixels };
    }

    private static Range GetRow(this WindowImage image, PixelRect region, int y)
    {
        var start = ((y * image.Width) + region.X) * 4;
        return start..(start + (region.Width * 4));
    }
}
