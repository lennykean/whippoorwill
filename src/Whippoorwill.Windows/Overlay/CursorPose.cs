namespace Whippoorwill.Windows.Overlay;

internal readonly record struct CursorPose
{
    public CursorPoint Position { get; init; }

    public double Facing { get; init; }

    public double FlightPitch { get; init; }

    public double Dip { get; init; }

    public double Hold { get; init; }

    public double PullPitch { get; init; }

    public double ElapsedMs { get; init; }

    public string Label { get; init; }

    public byte Opacity { get; init; }

    public byte LabelOpacity { get; init; }

    public int NextDelayMs { get; init; }

    public bool Flying { get; init; }

    public bool Hovering { get; init; }

    public bool Pressing { get; init; }

    public bool Occluded { get; init; }

    public bool CanInterrupt { get; init; }

    public int? ContactNumber { get; init; }
}
