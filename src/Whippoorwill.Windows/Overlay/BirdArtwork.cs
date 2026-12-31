using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

using SkiaSharp;

namespace Whippoorwill.Windows.Overlay;

internal sealed class BirdArtwork
{
    private const float Size = 96f;

    private static readonly ConcurrentDictionary<BirdPalette, BirdArtwork> Painted = [];

    private readonly SKPicture[] _wings;

    private BirdArtwork(BirdPalette palette)
    {
        using var stream = typeof(BirdArtwork).Assembly
            .GetManifestResourceStream("Whippoorwill.Windows.Overlay.Whippoorwill.svg")!;
        var parts = XDocument.Load(stream).Root!.Elements()
            .ToDictionary(group => group.Attribute("id")!.Value, group => Record(group, palette));

        Body = parts["body"];
        TurnAngle = parts["turn_angle"];
        TurnFront = parts["turn_front"];
        FoldedWing = parts["fold"];
        _wings = [.. new[] { "up", "mid", "fold", "low", "down", "low", "fold", "mid" }.Select(name => parts[name])];
    }

    internal SKPicture Body { get; }

    internal SKPicture TurnAngle { get; }

    internal SKPicture TurnFront { get; }

    internal SKPicture FoldedWing { get; }

    internal static BirdArtwork Get(BirdPalette palette)
    {
        return Painted.GetOrAdd(palette, static key => new BirdArtwork(key));
    }

    internal SKPicture GetWing(double elapsedMs, int beatMs)
    {
        return _wings[(long)(elapsedMs / beatMs) % _wings.Length];
    }

    /// <summary>Records the paths and circles from one SVG group using the session palette.</summary>
    private static SKPicture Record(XElement group, BirdPalette palette)
    {
        using var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(SKRect.Create(Size, Size));
        foreach (var element in group.Elements())
        {
            using var path = ReadPath(element);
            using var paint = new SKPaint { IsAntialias = true };
            paint.Color = SKColor.Parse(palette.MapFill(element.Attribute("fill")!.Value));
            canvas.DrawPath(path, paint);

            if (element.Attribute("stroke") is { } stroke)
            {
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = ReadNumber(element, "stroke-width");
                paint.Color = SKColor.Parse(stroke.Value);
                canvas.DrawPath(path, paint);
            }
        }

        return recorder.EndRecording();
    }

    private static SKPath ReadPath(XElement element)
    {
        if (element.Attribute("d") is { } data)
        {
            return SKPath.ParseSvgPathData(data.Value);
        }

        using var circle = new SKPathBuilder();
        circle.AddCircle(ReadNumber(element, "cx"), ReadNumber(element, "cy"), ReadNumber(element, "r"));
        return circle.Detach();
    }

    private static float ReadNumber(XElement element, string attribute)
    {
        return float.Parse(element.Attribute(attribute)!.Value, CultureInfo.InvariantCulture);
    }
}
