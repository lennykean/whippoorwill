using System;

using SkiaSharp;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Windows.Overlay;

internal sealed class BirdRenderer : IDisposable
{
    /// <summary>Cursor bounds relative to the bill tip, without a label or badge.</summary>
    internal static readonly PixelRect BirdBounds = new(-48, -48, 96, 96);

    /// <summary>Wider bounds for a cursor with an action label or session badge.</summary>
    internal static readonly PixelRect TextBounds = new(-160, -48, 320, 96);

    private static readonly SKColor Gold = new(255, 215, 0);
    private static readonly SKColor Turquoise = new(64, 224, 208);
    private static readonly SKColor MidnightBlue = new(25, 25, 112);

    private readonly bool _showLabel;
    private readonly BirdPalette _palette;
    private readonly BirdArtwork _artwork;

    private readonly Lazy<SKTypeface> _typeface = new(() =>
        SKTypeface.FromFamilyName("Segoe UI Semibold") ?? SKTypeface.Default);

    private readonly Lazy<SKFont> _font;
    private readonly Lazy<SKFont> _badgeFont;
    private readonly SKPaint _accentFill = new() { Style = SKPaintStyle.Fill, IsAntialias = true };

    private readonly SKPaint _accentRing = new()
    {
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 1.5f,
        IsAntialias = true
    };

    private readonly SKPathEffect _occludedDash = SKPathEffect.CreateDash([3f, 2.5f], 0);

    private readonly SKPaint _occludedRing = new()
    {
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 1.5f,
        IsAntialias = true
    };

    private readonly SKPaint _outlineRing = new()
    {
        Color = MidnightBlue,
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 1.5f,
        IsAntialias = true
    };

    private readonly SKPaint _pillPaint = new()
    {
        Color = SKColors.Black,
        Style = SKPaintStyle.Fill,
        IsAntialias = true
    };

    private readonly SKPaint _badgeBorderPaint = new()
    {
        Style = SKPaintStyle.Stroke,
        StrokeWidth = 0.85f,
        IsAntialias = true
    };

    private readonly SKPaint _badgeDotPaint = new()
    {
        Style = SKPaintStyle.Fill,
        IsAntialias = true
    };

    private readonly SKPaint _textPaint = new() { Color = SKColors.White, IsAntialias = true };

    internal BirdRenderer(bool showLabel = false, int slot = 0)
    {
        _showLabel = showLabel;
        _palette = BirdPalette.Get(slot);
        _artwork = BirdArtwork.Get(_palette);

        // Defer expensive font lookup until a cursor actually needs a label.
        _font = new Lazy<SKFont>(() => new SKFont(_typeface.Value, 12));
        _badgeFont = new Lazy<SKFont>(() => new SKFont(_typeface.Value, 9.5f));
        _occludedRing.PathEffect = _occludedDash;
    }

    public void Dispose()
    {
        _textPaint.Dispose();
        _badgeDotPaint.Dispose();
        _badgeBorderPaint.Dispose();
        _pillPaint.Dispose();
        _outlineRing.Dispose();
        _occludedRing.Dispose();
        _occludedDash.Dispose();
        _accentRing.Dispose();
        _accentFill.Dispose();
        DisposeIfCreated(_badgeFont);
        DisposeIfCreated(_font);
        DisposeIfCreated(_typeface);
    }

    internal void Paint(SKCanvas canvas, in CursorPose pose, string? badgeLabel = null)
    {
        var dip = Math.Max(pose.Hold, pose.Dip);
        if (!pose.Flying && !pose.Hovering)
        {
            DrawTargetRing(canvas, pose.Pressing ? Gold : Turquoise, dip, pose.Occluded);
        }

        if (Math.Abs(pose.Facing) < 0.999)
        {
            DrawTurningBird(canvas, in pose);
        }
        else
        {
            DrawBird(canvas, in pose, dip);
        }

        if (!string.IsNullOrEmpty(badgeLabel))
        {
            DrawAgentBadge(canvas, badgeLabel, pose.Facing);
        }
        else if (_showLabel && pose.LabelOpacity > 0 && !string.IsNullOrEmpty(pose.Label))
        {
            DrawLabel(canvas, pose.Label, pose.Facing, pose.LabelOpacity);
        }
    }

    private static void DisposeIfCreated<T>(Lazy<T> resource)
        where T : IDisposable
    {
        if (resource.IsValueCreated)
        {
            resource.Value.Dispose();
        }
    }

    private static string Ellipsize(string text, SKFont font, float maxWidth)
    {
        if (font.MeasureText(text) <= maxWidth)
        {
            return text;
        }

        const string ellipsis = "...";
        for (var length = text.Length - 1; length > 0; length--)
        {
            var candidate = text[..length] + ellipsis;
            if (font.MeasureText(candidate) <= maxWidth)
            {
                return candidate;
            }
        }

        return ellipsis;
    }

    private void DrawTargetRing(SKCanvas canvas, SKColor accent, double dip, bool occluded)
    {
        if (occluded)
        {
            _occludedRing.Color = accent;
            canvas.DrawCircle(0, 0, (float)(4 + (dip * 4)), _occludedRing);
            return;
        }

        _accentFill.Color = accent;
        _accentRing.Color = accent;
        canvas.DrawCircle(0, 0, 2f, _accentFill);
        canvas.DrawCircle(0, 0, 2f, _outlineRing);
        canvas.DrawCircle(0, 0, (float)(4 + (dip * 4)), _accentRing);
    }

    private void DrawBird(SKCanvas canvas, in CursorPose pose, double dip)
    {
        var direction = Math.Sign(pose.Facing);
        var sway = Math.Sin(pose.ElapsedMs * Math.PI / 240);
        var strain = 18 + pose.PullPitch + (7 * Math.Sin(pose.ElapsedMs * Math.PI / 104));
        var (lift, angle, beatMs) = pose switch
        {
            { Flying: true } => (1.5 * Math.Sin(pose.ElapsedMs * Math.PI / 160), pose.FlightPitch + (21 * dip), 40),
            { Hovering: true } => (2.5 * sway, -8 + (4 * sway), FlightPath.HoverBeatMs),
            { Hold: > 0 } => (0, -5 + ((strain + 5) * pose.Hold), 26),
            _ => (0, -5 + (26 * dip), 0)
        };

        // At full extension the bill tip at (94, 48) must touch the hotspot.
        canvas.Save();
        canvas.Translate((float)(direction * (-6 + (6 * dip))), (float)((lift - 5) * (1 - dip)));
        canvas.Scale(direction * 0.35f, 0.35f);
        canvas.RotateDegrees((float)angle);
        canvas.Translate(-94f, -48f);
        canvas.DrawPicture(_artwork.Body);
        canvas.DrawPicture(beatMs > 0 && pose is not { Hold: > 0 and <= 0.2 }
            ? _artwork.GetWing(pose.ElapsedMs, beatMs)
            : _artwork.FoldedWing);
        canvas.Restore();
    }

    private void DrawTurningBird(SKCanvas canvas, in CursorPose pose)
    {
        const float bodyCenterOffset = 20.7f;
        var facing = pose.Facing;
        var side = facing < 0 ? -1f : 1f;
        var lift = 1.5 * Math.Sin(pose.ElapsedMs * Math.PI / 160);
        var hop = -4.0 * Math.Sqrt(1.0 - (facing * facing));

        canvas.Save();
        canvas.Translate((float)(-bodyCenterOffset * facing), (float)(lift - 5 + hop));
        switch (Math.Abs(facing))
        {
            case >= 0.65:
                canvas.Scale((float)(facing * 0.35), 0.35f);
                canvas.RotateDegrees((float)pose.FlightPitch);
                canvas.Translate(-52f, -48f);
                canvas.DrawPicture(_artwork.Body);
                canvas.DrawPicture(_artwork.GetWing(pose.ElapsedMs, 40));
                break;
            case >= 0.28:
                canvas.Scale(side * 0.35f, 0.35f);
                canvas.RotateDegrees((float)pose.FlightPitch + (side * -6f));
                canvas.Translate(-48f, -48f);
                canvas.DrawPicture(_artwork.TurnAngle);
                break;
            default:
                canvas.Scale(0.35f, 0.35f);
                canvas.RotateDegrees((float)(-facing * 24.0));
                canvas.Translate(-48f, -48f);
                canvas.DrawPicture(_artwork.TurnFront);
                break;
        }

        canvas.Restore();
    }

    private void DrawAgentBadge(SKCanvas canvas, string label, double facing)
    {
        const float maxWidth = 280f;
        var text = Ellipsize(label, _badgeFont.Value, maxWidth);
        var textWidth = _badgeFont.Value.MeasureText(text);
        var pillWidth = textWidth + 16f;
        const float pillHeight = 14f;
        var centerX = (float)(-20.7 * facing);
        var left = Math.Clamp(centerX - (pillWidth / 2f), -148f, 148f - pillWidth);
        const float top = 16f;

        _pillPaint.Color = new SKColor(20, 18, 32, 185);
        _badgeBorderPaint.Color = _palette.BadgeAccent.WithAlpha(155);
        _badgeDotPaint.Color = _palette.BadgeAccent;
        _textPaint.Color = new SKColor(245, 245, 250, 235);

        var rect = SKRect.Create(left, top, pillWidth, pillHeight);
        canvas.DrawRoundRect(rect, 7f, 7f, _pillPaint);
        canvas.DrawRoundRect(rect, 7f, 7f, _badgeBorderPaint);
        canvas.DrawCircle(left + 6f, top + (pillHeight / 2f), 2.1f, _badgeDotPaint);

        var metrics = _badgeFont.Value.Metrics;
        var baseline = top + (pillHeight / 2f) - ((metrics.Ascent + metrics.Descent) / 2f);
        canvas.DrawText(text, left + 11f, baseline, SKTextAlign.Left, _badgeFont.Value, _textPaint);
    }

    private void DrawLabel(SKCanvas canvas, string label, double facing, byte opacity)
    {
        const float maxWidth = 136f;
        var text = Ellipsize(label, _font.Value, maxWidth);
        var textWidth = _font.Value.MeasureText(text);
        var pillWidth = textWidth + 14f;
        var left = facing > 0 ? -pillWidth : 0f;

        _pillPaint.Color = new SKColor(0, 0, 0, opacity);
        _textPaint.Color = new SKColor(255, 255, 255, opacity);
        canvas.DrawRoundRect(SKRect.Create(left, 16f, pillWidth, 23f), 10f, 10f, _pillPaint);

        var metrics = _font.Value.Metrics;
        var baseline = 16f + (23f / 2f) - ((metrics.Ascent + metrics.Descent) / 2f);
        canvas.DrawText(text, left + 7f, baseline, SKTextAlign.Left, _font.Value, _textPaint);
    }
}
