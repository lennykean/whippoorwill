using System;

using Microsoft.Extensions.Options;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class RegionViewService(IOptions<WhippoorwillOptions> options)
{
    private const int AutoScaleTargetPixels = 1200;
    private const int MaxAutoScale = 64;
    private const int MaxAutoScaleOutputDimension = 4096;

    internal RegionView CreateView(PixelRect bounds, int grid, int? explicitScale)
    {
        if (explicitScale is { } requestedScale)
        {
            return new RegionView(bounds, grid, requestedScale);
        }

        var longEdge = Math.Max(bounds.Width, bounds.Height);
        if (longEdge > options.Value.MaxImageDimension)
        {
            return CreateOverviewView(bounds, grid);
        }

        // Thin crops may need extra magnification for legible cells.
        var scale = Math.Clamp(AutoScaleTargetPixels / longEdge, 1, MaxAutoScale);
        var readable = new RegionView(bounds, grid, Math.Max(scale, Math.Ceiling(ReadableScale(bounds, grid))));
        return Math.Max(readable.OutputWidth, readable.OutputHeight) <= MaxAutoScaleOutputDimension
            ? readable
            : new RegionView(bounds, grid, scale);
    }

    internal RegionView CreateOverviewView(PixelRect bounds, int grid)
    {
        var longEdge = Math.Max(bounds.Width, bounds.Height);
        if (options.Value.MaxImageDimension is not { } cap || longEdge <= cap)
        {
            return new RegionView(bounds, grid, 1);
        }

        // Preserve readable grid cells even when the image exceeds the size limit.
        var scale = cap / (double)longEdge;
        var readableScale = ReadableScale(bounds, grid);
        return new RegionView(bounds, grid, readableScale <= 1 ? Math.Max(scale, readableScale) : scale);
    }

    private static double ReadableScale(PixelRect bounds, int grid)
    {
        return grid * RegionView.MinCellPixels / (double)Math.Min(bounds.Width, bounds.Height);
    }
}
