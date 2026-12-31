namespace Whippoorwill.Abstractions;

/// <summary>Identifies a non-activating window state or z-order action.</summary>
public enum WindowStateAction
{
    /// <summary>Restores a minimized or maximized window without activating it.</summary>
    Restore,

    /// <summary>Minimizes a window without activating it.</summary>
    Minimize,

    /// <summary>Moves a window to the bottom of the z-order without activating it.</summary>
    SendToBack,

    /// <summary>Requests closure through the window's normal close handler.</summary>
    Close
}
