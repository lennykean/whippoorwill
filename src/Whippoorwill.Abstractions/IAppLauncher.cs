using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Whippoorwill.Abstractions;

/// <summary>Launches installed Windows executables without requesting window activation.</summary>
public interface IAppLauncher
{
    /// <summary>Starts an application and optionally waits for its first window.</summary>
    /// <param name="app">Installed application name or absolute <c>.exe</c> path.</param>
    /// <param name="arguments">Command-line arguments, one per entry.</param>
    /// <param name="waitForWindowMs">Maximum wait for a top-level window in milliseconds.</param>
    /// <param name="cancellationToken">Cancels the wait for a window.</param>
    /// <returns>Launch details, including the window if it appeared in time.</returns>
    /// <exception cref="ToolException">The program is unavailable, disallowed or failed to start.</exception>
    ValueTask<LaunchedApp> LaunchAsync(
        string app,
        IReadOnlyList<string>? arguments,
        int waitForWindowMs,
        CancellationToken cancellationToken);
}
