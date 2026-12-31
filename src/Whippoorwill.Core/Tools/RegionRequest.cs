using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed record RegionRequest(int X, int Y, int Width, int Height)
{
    /// <summary>Resolves a region in client pixels and checks the source bounds.</summary>
    internal PixelRect Resolve(WindowInfo window, RegionView? view)
    {
        var region = new PixelRect(X, Y, Width, Height);
        var place = view is null ? region : view.ResolveRegion(region);
        return place is { } inside && window.Area.Contains(inside)
            ? inside
            : throw new ToolException(ToolErrors.InvalidRegion);
    }
}
