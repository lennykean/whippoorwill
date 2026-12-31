namespace Whippoorwill.Abstractions;

/// <summary>Button presses delivered as one gesture.</summary>
/// <param name="Button">Mouse button to press.</param>
/// <param name="Count">Number of presses, from one to three.</param>
/// <param name="IntervalMs">Time between presses in milliseconds.</param>
/// <param name="Modifiers">Modifier state reported to the receiving application.</param>
/// <param name="BarrelRolls">Number of rolls during the cursor's approach.</param>
public sealed record PointerClick(
    PointerButton Button = PointerButton.Left,
    int Count = 1,
    int IntervalMs = 260,
    PointerModifiers Modifiers = PointerModifiers.None,
    int BarrelRolls = 0)
{
    /// <summary>Gets whether the click prepares a field for text entry. Known buttons must be rejected.</summary>
    public bool ForTyping { get; init; }

    /// <summary>Previous text target used to recognize repeated clicks on a named control.</summary>
    public TextTarget? PreviousTarget { get; init; }
}
