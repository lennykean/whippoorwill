namespace Whippoorwill.Abstractions;

/// <summary>Requests state, z-order and bounds changes without requesting activation.</summary>
public interface IWindowController
{
    /// <summary>Applies a state change or outer bounds in physical screen coordinates.</summary>
    /// <exception cref="ToolException">The target refused the change or stopped responding.</exception>
    void Apply(WindowInfo window, WindowControlRequest request);

    /// <summary>Returns the outer bounds in physical screen pixels, or null if the window is gone.</summary>
    PixelRect? GetOuterBounds(WindowInfo window);
}
