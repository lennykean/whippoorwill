namespace Whippoorwill.Abstractions;

/// <summary>Appearance and timing of the cursor overlay.</summary>
public sealed class CursorOptions
{
    /// <summary>Shows the action label beside the cursor.</summary>
    public bool ShowLabel { get; set; }

    /// <summary>Flight speed multiplier. A value of 2 doubles the default speed.</summary>
    public double Speed { get; set; } = 1;

    /// <summary>Idle time in milliseconds until the cursor is hidden.</summary>
    public int IdleHideMs { get; set; } = 20000;
}
