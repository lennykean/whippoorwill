using System;

namespace Whippoorwill.Abstractions;

/// <summary>Modifier flags delivered in Win32 pointer message <c>wParam</c> values without stealing focus.</summary>
[Flags]
public enum PointerModifiers
{
    /// <summary>No modifier keys held.</summary>
    None = 0,

    /// <summary>The Control modifier (<c>MK_CONTROL</c>).</summary>
    Control = 1,

    /// <summary>The Shift modifier (<c>MK_SHIFT</c>).</summary>
    Shift = 2
}
