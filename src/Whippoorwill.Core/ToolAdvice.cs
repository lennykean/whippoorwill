using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

/// <summary>Default recovery advice for errors without a more specific explanation.</summary>
internal static class ToolAdvice
{
    internal static string? For(string error)
    {
        return error switch
        {
            ToolErrors.WindowNotFound => "There is no such window, or it was closed. See list_windows.",
            ToolErrors.WindowUnavailable => "Check list_windows for a dialog or a change in the target window.",
            ToolErrors.WindowChanged =>
                "The window moved, changed its size or title, was closed or came to the front. Look again.",
            ToolErrors.WindowUnresponsive => "The window does not answer. Wait a moment before you try again.",
            ToolErrors.WindowControlFailed => "The window refused the change.",
            ToolErrors.StaleScreenshot =>
                "There was a newer look or input since this picture, nobody used it for five minutes, or the id is " +
                "wrong. Look again.",
            ToolErrors.ScreenshotUnavailable => "No picture of the window could be taken.",
            ToolErrors.ObservationRequired =>
                "Use get_window_state to find the control again. After input, only controls that Whippoorwill " +
                "can still identify keep their numbers.",
            ToolErrors.ElementUnavailable => "The control is gone, renamed, disabled or out of view. Look again.",
            ToolErrors.InvalidReceiver => "What is at this point is disabled or belongs to another program.",
            ToolErrors.InvalidCells => "The picture has no such cells. Its grid shows their names, as in C2 or C2:F5.",
            ToolErrors.InvalidRegion => "The region has to lie inside the window or the picture.",
            ToolErrors.ViewTooLarge => "The picture would be too large. Choose a smaller region or scale.",
            ToolErrors.GridTooDense => "The cells would be too small to read. Choose a smaller grid or a larger scale.",
            ToolErrors.ClickRequired =>
                "Click the field first, or pass its element_index. Enter, Tab and Escape can move to another field.",
            ToolErrors.InputUnavailable =>
                "Whippoorwill could not coordinate input with other sessions. No input was sent. Try again later.",
            ToolErrors.InputRejected => "The program did not accept the input, so nothing happened.",
            ToolErrors.PartialInput =>
                "The input stopped partway, and some of it may have arrived. Look before you repeat anything.",
            ToolErrors.ScrollPointObscured =>
                "Another window covers this point, so nothing was sent. Another point of the same area may be visible.",
            ToolErrors.KeyboardTargetUnavailable =>
                "The field is gone, hidden or disabled, or its window came to the front. Click it again.",
            ToolErrors.CursorUnavailable => "Your cursor did not get there in time, so nothing was sent.",
            ToolErrors.ClipboardEmpty => "There is no text on the clipboard.",
            ToolErrors.ClipboardUnavailable => "Windows could not access the clipboard. Try again.",
            ToolErrors.SelectionEmpty => "No text is selected.",
            ToolErrors.InvalidText => "The text is empty, too long, or has control characters.",
            ToolErrors.AppNotFound => "There is no such program.",
            ToolErrors.LaunchFailed => "Windows could not start the program.",
            ToolErrors.WaitTimeout => "It did not happen in time. Look at the window.",
            _ => null
        };
    }
}
