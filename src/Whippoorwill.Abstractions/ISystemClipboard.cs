namespace Whippoorwill.Abstractions;

/// <summary>Accesses the Windows text clipboard without activating a window.</summary>
public interface ISystemClipboard
{
    /// <summary>Reads Unicode text, returning null if the clipboard has none.</summary>
    /// <exception cref="ToolException">Windows could not open or read the clipboard.</exception>
    string? ReadText();

    /// <summary>Replaces all clipboard formats with Unicode text.</summary>
    /// <exception cref="ToolException">A failed write can leave the clipboard empty after clearing.</exception>
    void WriteText(string text);
}
