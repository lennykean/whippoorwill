using System;

namespace Whippoorwill.Windows.Overlay;

internal static class FlightPath
{
    internal const double BarrelRollDurationMs = 1050.0;
    internal const double BarrelRollRadiusPixels = 54.0;
    internal const double FadeOutDurationMs = 400.0;
    internal const int HoverBeatMs = 46;

    private const double MaxPitchDegrees = 45.0;
    private const double MaxArcHeightPixels = 24.0;
    private const double FadeInDurationMs = 100.0;

    /// <summary>Scales flight time logarithmically with distance.</summary>
    internal static double ComputeDurationMs(double distance)
    {
        return 120.0 + (70.0 * Math.Log2(1.0 + (distance / 40.0)));
    }

    internal static (CursorPoint Position, double Pitch) EvaluateArc(
        CursorPoint start,
        CursorPoint target,
        double progress)
    {
        var dx = target.X - start.X;
        var dy = target.Y - start.Y;
        var s = EaseInOutCubic(progress);
        var arcHeight = Math.Min(MaxArcHeightPixels, Math.Abs(dx) * 0.07);
        var tangentY = dy - (arcHeight * Math.PI * Math.Cos(s * Math.PI));
        var flare = 1.0 - Smoothstep(0.7, 1.0, progress);
        return (
            new CursorPoint(start.X + (dx * s), start.Y + (dy * s) - (arcHeight * Math.Sin(s * Math.PI))),
            ComputePitch(dx, tangentY) * flare);
    }

    internal static double EaseInOutCubic(double progress)
    {
        return progress < 0.5
            ? 4.0 * progress * progress * progress
            : 1.0 - (Math.Pow((-2.0 * progress) + 2.0, 3.0) / 2.0);
    }

    internal static double SmoothCruise(double progress)
    {
        const double ramp = 0.14;
        const double cruiseSpeed = 1.0 / (1.0 - ramp);
        if (progress < ramp)
        {
            return 0.5 * cruiseSpeed * progress * progress / ramp;
        }

        if (progress <= 1.0 - ramp)
        {
            return cruiseSpeed * (progress - (0.5 * ramp));
        }

        var rest = 1.0 - progress;
        return 1.0 - (0.5 * cruiseSpeed * rest * rest / ramp);
    }

    internal static double Smoothstep(double edge0, double edge1, double value)
    {
        var t = Math.Clamp((value - edge0) / (edge1 - edge0), 0.0, 1.0);
        return t * t * (3.0 - (2.0 * t));
    }

    internal static double ComputePitch(double tangentX, double tangentY)
    {
        var degrees = Math.Atan2(tangentY, Math.Abs(tangentX)) * 180.0 / Math.PI;
        return Math.Clamp(degrees, -MaxPitchDegrees, MaxPitchDegrees);
    }

    /// <summary>Places the bill down on each whole beat and up halfway between beats.</summary>
    internal static double ComputeDip(double pecks)
    {
        return Math.Pow(Math.Abs(Math.Cos(Math.PI * pecks)), 3);
    }

    internal static byte FadeOutOpacity(double remainingMs)
    {
        return (byte)Math.Round(Math.Clamp(remainingMs / FadeOutDurationMs, 0.0, 1.0) * 255.0);
    }

    internal static byte FadeInOpacity(byte startOpacity, double elapsedMs)
    {
        var progress = Math.Clamp((elapsedMs + 8) / FadeInDurationMs, 0.0, 1.0);
        return (byte)Math.Round(double.Lerp(startOpacity, 255.0, progress));
    }
}
