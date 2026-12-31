using System.Globalization;

using SkiaSharp;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

internal static class RegionRenderer
{
    private static readonly SKColor BackgroundColor = new(18, 31, 48);
    private static readonly SKColor DarkLineColor = new(0, 0, 0, 125);
    private static readonly SKColor LightLineColor = new(127, 255, 212, 180);
    private static readonly SKColor LabelColor = new(127, 255, 212);

    /// <summary>Disables adaptive PNG filtering to reduce encoding time.</summary>
    private static readonly SKPngEncoderOptions Encoding = new(SKPngEncoderFilterFlags.None, 3);

    internal static byte[] Render(WindowImage source, RegionView view)
    {
        var sourceInfo = new SKImageInfo(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var image = SKImage.FromPixelCopy(sourceInfo, source.Pixels, sourceInfo.RowBytes);
        using var surface = SKSurface.Create(sourceInfo.WithSize(view.OutputWidth, view.OutputHeight));
        if (image is null || surface is null)
        {
            throw new ToolException(ToolErrors.ScreenshotUnavailable);
        }

        var bounds = view.Bounds;
        var sampling = view.Scale < 1
            ? new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)
            : new SKSamplingOptions(SKFilterMode.Nearest);
        surface.Canvas.Clear(BackgroundColor);
        surface.Canvas.DrawImage(
            image,
            SKRect.Create(bounds.X, bounds.Y, bounds.Width, bounds.Height),
            SKRect.Create(view.Margin, view.Margin, view.ContentWidth, view.ContentHeight),
            sampling);

        if (view.Grid > 0)
        {
            DrawGrid(surface.Canvas, view);
        }

        using var pixels = surface.PeekPixels();
        using var png = pixels.Encode(Encoding);
        return png?.ToArray() ?? throw new ToolException(ToolErrors.ScreenshotUnavailable);
    }

    private static void DrawGrid(SKCanvas canvas, RegionView view)
    {
        using var dark = new SKPaint { Color = DarkLineColor, StrokeWidth = 2 };
        using var light = new SKPaint { Color = LightLineColor, StrokeWidth = 1 };
        using var label = new SKPaint { Color = LabelColor, IsAntialias = true };
        using var typeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
        using var font = new SKFont(typeface ?? SKTypeface.Default, 13);
        var baseline = -(font.Metrics.Ascent + font.Metrics.Descent) / 2f;
        var margin = view.Margin;

        for (var i = 0; i < view.Grid; i++)
        {
            var left = margin + (i * view.ContentWidth / view.Grid);
            var right = margin + ((i + 1) * view.ContentWidth / view.Grid);
            var top = margin + (i * view.ContentHeight / view.Grid);
            var bottom = margin + ((i + 1) * view.ContentHeight / view.Grid);

            var column = ((char)('A' + i)).ToString();
            var row = (i + 1).ToString(CultureInfo.InvariantCulture);
            canvas.DrawText(column, (left + right) / 2f, (margin / 2f) + baseline, SKTextAlign.Center, font, label);
            canvas.DrawText(row, margin / 2f, ((top + bottom) / 2f) + baseline, SKTextAlign.Center, font, label);

            if (i > 0)
            {
                foreach (var line in new[] { dark, light })
                {
                    canvas.DrawLine(left, margin, left, view.OutputHeight, line);
                    canvas.DrawLine(margin, top, view.OutputWidth, top, line);
                }
            }
        }
    }
}
