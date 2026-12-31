namespace Whippoorwill.Abstractions;

/// <summary>Defines the error codes that tools return.</summary>
public static class ToolErrors
{
    /// <summary>There is no tool with this name.</summary>
    public const string UnknownTool = "unknown_tool";

    /// <summary>The arguments violate the tool schema or conflict with each other.</summary>
    public const string InvalidArguments = "invalid_arguments";

    /// <summary>The server requires an explicit agent session.</summary>
    public const string SessionRequired = "session_required";

    /// <summary>The session is unknown to this server.</summary>
    public const string UnknownSession = "unknown_session";

    /// <summary>The window does not exist, is hidden or was closed.</summary>
    public const string WindowNotFound = "window_not_found";

    /// <summary>Several windows match the application name.</summary>
    public const string AmbiguousWindow = "ambiguous_window";

    /// <summary>The target changed since inspection or came to the foreground.</summary>
    public const string WindowChanged = "window_changed";

    /// <summary>The target is currently unavailable for this action.</summary>
    public const string WindowUnavailable = "window_unavailable";

    /// <summary>The window did not respond within the timeout.</summary>
    public const string WindowUnresponsive = "window_unresponsive";

    /// <summary>The window refused a new state or new bounds.</summary>
    public const string WindowControlFailed = "window_control_failed";

    /// <summary>The screenshot is unavailable in this session or has expired after input.</summary>
    public const string StaleScreenshot = "stale_screenshot";

    /// <summary>The window could not be captured.</summary>
    public const string ScreenshotUnavailable = "screenshot_unavailable";

    /// <summary>The element index requires a fresh inspection.</summary>
    public const string ObservationRequired = "observation_required";

    /// <summary>The control is unknown, gone, renamed, disabled or out of view.</summary>
    public const string ElementUnavailable = "element_unavailable";

    /// <summary>The request identifies no control, point or cell.</summary>
    public const string InvalidPlace = "invalid_place";

    /// <summary>The point is not in the window.</summary>
    public const string OutsideWindow = "outside_window";

    /// <summary>A different control, menu or popup covers the target.</summary>
    public const string Covered = "covered";

    /// <summary>The receiver cannot accept input or belongs to another process.</summary>
    public const string InvalidReceiver = "invalid_receiver";

    /// <summary>The requested cells fall outside the screenshot grid.</summary>
    public const string InvalidCells = "invalid_cells";

    /// <summary>The region extends beyond the window or screenshot.</summary>
    public const string InvalidRegion = "invalid_region";

    /// <summary>The requested image exceeds the size limit.</summary>
    public const string ViewTooLarge = "view_too_large";

    /// <summary>The requested grid would make individual cells too small.</summary>
    public const string GridTooDense = "grid_too_dense";

    /// <summary>The target does not support this action.</summary>
    public const string UnsupportedAction = "unsupported_action";

    /// <summary>The control does not accept this kind of text input.</summary>
    public const string UnsupportedInput = "unsupported_input";

    /// <summary>The key or chord is unknown or unavailable for background input.</summary>
    public const string UnsupportedKey = "unsupported_key";

    /// <summary>The control does not support whole-field replacement.</summary>
    public const string UnsupportedValue = "unsupported_value";

    /// <summary>Input requires a fresh click or an explicit field target.</summary>
    public const string ClickRequired = "click_required";

    /// <summary>The drag has no length or would take too long.</summary>
    public const string InvalidDrag = "invalid_drag";

    /// <summary>The text violates length or character restrictions.</summary>
    public const string InvalidText = "invalid_text";

    /// <summary>The server could not coordinate input with other Whippoorwill processes.</summary>
    public const string InputUnavailable = "input_unavailable";

    /// <summary>Dispatch failed before the first input message was accepted.</summary>
    public const string InputRejected = "input_rejected";

    /// <summary>Input may have reached the target. Inspect the result before retrying.</summary>
    public const string PartialInput = "partial_input";

    /// <summary>Occlusion prevents reliable wheel delivery to this browser.</summary>
    public const string ScrollPointObscured = "scroll_point_obscured";

    /// <summary>The previous keyboard target is no longer available for input.</summary>
    public const string KeyboardTargetUnavailable = "keyboard_target_unavailable";

    /// <summary>The cursor overlay did not reach the target in time.</summary>
    public const string CursorUnavailable = "cursor_unavailable";

    /// <summary>There is no text on the clipboard.</summary>
    public const string ClipboardEmpty = "clipboard_empty";

    /// <summary>Windows could not read or replace the shared clipboard contents.</summary>
    public const string ClipboardUnavailable = "clipboard_unavailable";

    /// <summary>No text is selected.</summary>
    public const string SelectionEmpty = "selection_empty";

    /// <summary>The program was not found.</summary>
    public const string AppNotFound = "app_not_found";

    /// <summary>The program could not be started.</summary>
    public const string LaunchFailed = "launch_failed";

    /// <summary>The wait condition was not met before the timeout.</summary>
    public const string WaitTimeout = "wait_timeout";
}
