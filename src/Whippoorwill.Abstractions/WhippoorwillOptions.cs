namespace Whippoorwill.Abstractions;

/// <summary>Configures Whippoorwill runtime behavior.</summary>
public sealed class WhippoorwillOptions
{
    /// <summary>Cursor appearance and animation settings.</summary>
    public CursorOptions Cursor { get; } = new();

    /// <summary>Optional local directory for JSONL diagnostic traces.</summary>
    public string? TraceDirectory { get; set; }

    /// <summary>Longest edge of an overview screenshot in pixels. Null preserves native resolution.</summary>
    public int? MaxImageDimension { get; set; } = 1536;
}
