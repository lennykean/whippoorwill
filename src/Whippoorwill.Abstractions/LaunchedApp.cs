namespace Whippoorwill.Abstractions;

/// <summary>Process and window information observed during launch.</summary>
/// <param name="ProcessId">ID of the launched process.</param>
/// <param name="ExecutablePath">Full path of the executable.</param>
/// <param name="Window">First matching window, or null if none appeared during the wait.</param>
/// <param name="ForegroundChanged">Whether foreground changed during launch.</param>
public sealed record LaunchedApp(int ProcessId, string ExecutablePath, WindowInfo? Window, bool ForegroundChanged);
