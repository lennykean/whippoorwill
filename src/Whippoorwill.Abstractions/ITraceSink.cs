namespace Whippoorwill.Abstractions;

/// <summary>Correlates tool calls, input events and foreground changes.</summary>
public interface ITraceSink
{
    /// <summary>Starts sampling the foreground window for a tool call until the returned scope is disposed.</summary>
    ITraceActionScope BeginAction(string tool, nint window);

    /// <summary>Associates an event with the current tool call.</summary>
    void Write(string name, nint hwnd = 0, string? detail = null, int? value = null);
}
