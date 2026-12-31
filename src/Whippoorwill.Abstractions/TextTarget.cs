namespace Whippoorwill.Abstractions;

/// <summary>A field or selection that can be reused for a subsequent text operation.</summary>
/// <param name="Field">Click or drag target that established the field or selection.</param>
public abstract record TextTarget(PointerTarget Field)
{
    /// <summary>Gets the window whose input history determines whether this target is still current.</summary>
    public WindowInfo Window => Field.Window;

    /// <summary>Requires a fresh click before reusing the original field by name or position.</summary>
    public bool MayHaveMoved { get; init; }
}
