using System;
using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using SkiaSharp;

using Whippoorwill.Windows.Overlay;

namespace Whippoorwill.Test.Core;

[TestFixture]
public sealed class BirdRendererTests
{
    private const int Width = 400;
    private const int Height = 240;

    private static readonly double[] Directions = [-1, 1];
    private static readonly long[] Beats = [0, 60, 120, 180, 240, 300, 360, 420];
    private static readonly string?[] Badges = [null, new('W', 32)];

    private static readonly Dictionary<string, CursorPose[]> Movements = new()
    {
        ["flight"] = [.. new[] { -45.0, 0, 45 }.Select(pitch => Create() with { Flying = true, FlightPitch = pitch })],
        ["turn"] = [.. new[] { 0, 0.3, 0.6, 0.9 }.Select(facing => Create() with { Flying = true, Facing = facing })],
        ["swoop"] = [Create() with { Flying = true, FlightPitch = 45, Dip = 0.5 }],
        ["peck"] = [Create() with { Pressing = true, Dip = 1 }, Create() with { Pressing = true }],
        ["covered peck"] = [Create() with { Occluded = true, Dip = 1 }],
        ["pull"] = [.. new[] { -60.0, 0, 60 }.Select(pitch => Create() with { Hold = 1, PullPitch = pitch })],
        ["hover"] = [Create() with { Hovering = true }],
        ["label"] = [Create() with { Hovering = true, Label = "LongApplicationName  ·  Double click" }]
    };

    private static IEnumerable<string> MovementNames => Movements.Keys;

    [Test]
    public void Paint_StaysInsideItsRoom(
        [ValueSource(nameof(MovementNames))] string movement,
        [Values] bool withText)
    {
        using var bird = new BirdRenderer(showLabel: withText);
        var room = withText ? BirdRenderer.TextBounds : BirdRenderer.BirdBounds;
        var allowed = SKRectI.Create(room.X, room.Y, room.Width, room.Height);
        var bounds = Movements[movement]
            .SelectMany(pose => Directions.Select(direction => pose with { Facing = pose.Facing * direction }))
            .SelectMany(pose => Beats.Select(beat => pose with { ElapsedMs = beat }))
            .SelectMany(pose => Badges.Take(withText ? 2 : 1).Select(badge => MeasureBounds(Render(bird, pose, badge))))
            .ToList();

        using var scope = Assert.EnterMultipleScope();
        Assert.That(bounds, Has.None.EqualTo(SKRectI.Empty));
        Assert.That(bounds.FindAll(painted => !allowed.Contains(painted)), Is.Empty);
    }

    [Test]
    public void Paint_ShowsTheNumberAfterALongName()
    {
        using var bird = new BirdRenderer();
        var second = Render(bird, Create(), "accessibility regression testing (2)");
        var third = Render(bird, Create(), "accessibility regression testing (3)");

        Assert.That(second, Is.Not.EqualTo(third));
    }

    [Test]
    public void Paint_GivesEverySlotItsOwnColors()
    {
        var birds = Enumerable.Range(0, BirdPalette.Count).Select(slot =>
        {
            using var bird = new BirdRenderer(slot: slot);
            return Convert.ToHexString(Render(bird, Create()));
        });

        Assert.That(birds, Is.Unique);
    }

    private static CursorPose Create()
    {
        return new CursorPose { Facing = 1, LabelOpacity = 255 };
    }

    private static byte[] Render(BirdRenderer renderer, CursorPose pose, string? badge = null)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        canvas.Translate(Width / 2, Height / 2);
        renderer.Paint(canvas, in pose, badge);
        canvas.Flush();
        return bitmap.GetPixelSpan().ToArray();
    }

    private static SKRectI MeasureBounds(byte[] pixels)
    {
        var painted = Enumerable.Range(0, Width * Height).Where(i => pixels[(i * 4) + 3] > 0).ToList();
        return painted.Count == 0
            ? SKRectI.Empty
            : new SKRectI(
                painted.Min(i => i % Width) - (Width / 2),
                painted.Min(i => i / Width) - (Height / 2),
                painted.Max(i => i % Width) + 1 - (Width / 2),
                painted.Max(i => i / Width) + 1 - (Height / 2));
    }
}
