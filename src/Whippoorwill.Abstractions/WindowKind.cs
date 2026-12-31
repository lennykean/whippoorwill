namespace Whippoorwill.Abstractions;

/// <summary>Classifies top-level windows, dialogs and transient UI.</summary>
public enum WindowKind
{
    /// <summary>A titled top-level window without an owner.</summary>
    Window,

    /// <summary>A dialog or other titled window with an owner.</summary>
    Dialog,

    /// <summary>A context menu or the list of a dropdown.</summary>
    Menu,

    /// <summary>A standard Win32 tooltip of class <c>tooltips_class32</c>.</summary>
    Tooltip,

    /// <summary>Any other window without a title.</summary>
    Popup
}
