using System;
using System.Globalization;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

/// <summary>Represents a cropped, scaled, and optionally gridded coordinate view over a captured frame.</summary>
/// <param name="Bounds">The crop rectangle in original client pixels.</param>
/// <param name="Grid">Number of grid divisions per axis (0 hides the grid).</param>
/// <param name="Scale">Output pixels per original pixel, below 1 when the image is downscaled.</param>
internal sealed record RegionView(PixelRect Bounds, int Grid, double Scale)
{
    internal const int MinCellPixels = 20;

    private const int LabelMargin = 28;
    private const int MaxDimension = 16384;
    private const long MaxPixels = 25000000;

    internal int Margin => Grid == 0 ? 0 : LabelMargin;

    internal int ContentWidth => Math.Max(1, (int)Math.Round(Bounds.Width * Scale));

    internal int ContentHeight => Math.Max(1, (int)Math.Round(Bounds.Height * Scale));

    internal int OutputWidth => ContentWidth + Margin;

    internal int OutputHeight => ContentHeight + Margin;

    internal void EnsureReadable()
    {
        if (OutputWidth > MaxDimension || OutputHeight > MaxDimension || (long)OutputWidth * OutputHeight > MaxPixels)
        {
            throw new ToolException(ToolErrors.ViewTooLarge);
        }

        if (Grid > 0 && (Math.Min(Bounds.Width, Bounds.Height) < Grid ||
            Math.Min(ContentWidth, ContentHeight) / Grid < MinCellPixels))
        {
            throw new ToolException(ToolErrors.GridTooDense);
        }
    }

    internal PixelRect? Select(string cells)
    {
        var parts = cells.Split(':');
        if (parts.Length > 2 || !ParseCell(parts[0], out var first) || !ParseCell(parts[^1], out var last) ||
            last.X < first.X || last.Y < first.Y)
        {
            return null;
        }

        var left = Bounds.X + Column(first.X);
        var top = Bounds.Y + Row(first.Y);
        var right = Bounds.X + Column(last.X + 1);
        var bottom = Bounds.Y + Row(last.Y + 1);
        if (right <= left || bottom <= top)
        {
            return null;
        }

        return new PixelRect(left, top, right - left, bottom - top);
    }

    internal PixelPoint? ResolveTarget(string? cell, double? x, double? y)
    {
        if (cell is not null)
        {
            return cell.Contains(':') ? null : Select(cell)?.Center;
        }

        if (x >= Margin && x < OutputWidth && y >= Margin && y < OutputHeight)
        {
            return new PixelPoint(
                Bounds.X + (int)((x.Value - Margin) * Bounds.Width / ContentWidth),
                Bounds.Y + (int)((y.Value - Margin) * Bounds.Height / ContentHeight));
        }

        return null;
    }

    /// <summary>Maps a picture region to client pixels, rounding outward to include partial pixels.</summary>
    internal PixelRect? ResolveRegion(PixelRect region)
    {
        if (!new PixelRect(Margin, Margin, ContentWidth, ContentHeight).Contains(region))
        {
            return null;
        }

        var left = Math.Floor((region.X - Margin) * Bounds.Width / (double)ContentWidth);
        var top = Math.Floor((region.Y - Margin) * Bounds.Height / (double)ContentHeight);
        var right = Math.Ceiling((region.Right - Margin) * Bounds.Width / (double)ContentWidth);
        var bottom = Math.Ceiling((region.Bottom - Margin) * Bounds.Height / (double)ContentHeight);
        return new PixelRect(Bounds.X + (int)left, Bounds.Y + (int)top, (int)(right - left), (int)(bottom - top));
    }

    private int Column(int index)
    {
        return index * Bounds.Width / Grid;
    }

    private int Row(int index)
    {
        return index * Bounds.Height / Grid;
    }

    private bool ParseCell(string value, out PixelPoint point)
    {
        point = default;
        if (value.Length is < 2 or > 3 || value[1] == '0' ||
            !int.TryParse(value.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var row))
        {
            return false;
        }

        point = new PixelPoint(char.ToUpperInvariant(value[0]) - 'A', row - 1);
        return point.X >= 0 && point.X < Grid && point.Y >= 0 && point.Y < Grid;
    }
}
