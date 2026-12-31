namespace Whippoorwill.Core.Tools;

/// <summary>Identifies a target by control, point or screenshot cell.</summary>
internal record PlaceRequest
{
    public long? Window { get; init; }

    public int? ElementIndex { get; init; }

    public double? X { get; init; }

    public double? Y { get; init; }

    public string? ScreenshotId { get; init; }

    public string? Cell { get; init; }
}
