using Whippoorwill.Abstractions;

namespace Whippoorwill.Windows.Overlay;

internal sealed record CursorCue(
    CursorPoint Target,
    string Label,
    int Pecks = 0,
    int PeckDurationMs = CursorCue.NaturalPeckMs,
    int BarrelRolls = 0,
    bool InPlaceRoll = false,
    PixelPoint? Pull = null,
    nint TargetHandle = 0)
{
    internal const int NaturalPeckMs = 260;

    internal CursorVisit Visit { get; init; } = new();
}
