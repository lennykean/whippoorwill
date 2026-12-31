using System.Linq;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

internal sealed class WindowResolver(IWindowCatalog catalog, ITraceSink trace)
{
    private const int MaxQuestions = 5;

    internal WindowInfo Resolve(long? id, string? app = null)
    {
        var match = id is { } handle ? catalog.Find((nint)handle) : FindMainWindow(app);
        if (match is null)
        {
            throw new ToolException(ToolErrors.WindowNotFound);
        }

        trace.Write("target", match.Handle, value: match.ProcessId);
        return match;
    }

    /// <summary>Checks the batch's foreground stop condition before allowing a change.</summary>
    internal WindowInfo ResolveForChange(long? id)
    {
        var window = Resolve(id);
        BatchScope.Current?.NoticeWindows(catalog.Enumerate(), window);
        return BatchScope.Current?.MustStop == true
            ? throw new ToolException(ToolErrors.WindowChanged, "The window came to the front.")
            : window;
    }

    internal WindowInfo ResolveForInput(long? id)
    {
        var window = ResolveForChange(id);
        if (window.Minimized)
        {
            throw new ToolException(
                ToolErrors.WindowUnavailable, "The window is minimized. Restore it with manage_window.");
        }

        if (!catalog.IsEnabled(window.Handle))
        {
            throw new ToolException(
                ToolErrors.WindowUnavailable, "The window waits for a dialog. Find it with list_windows.");
        }

        EnsureAnswering(window);
        return window;
    }

    internal void EnsureAnswering(WindowInfo window)
    {
        if (catalog.IsHung(window.Handle))
        {
            throw new ToolException(ToolErrors.WindowUnresponsive);
        }
    }

    /// <summary>Retries briefly while the window finishes processing earlier input.</summary>
    internal void WaitUntilAnswering(WindowInfo window)
    {
        // Each probe can already block for one second.
        if (!Enumerable.Range(0, MaxQuestions).Any(_ => catalog.IsAnswering(window.Handle)))
        {
            throw new ToolException(ToolErrors.WindowUnresponsive);
        }
    }

    internal string DescribeFreshness(WindowInfo window)
    {
        return catalog.MayHaveStaleFrame(window)
            ? "\nOther windows cover this one completely. The browser may still show an old frame after a refresh."
            : string.Empty;
    }

    /// <summary>Excludes owned dialogs and menus from application name matches.</summary>
    internal WindowInfo[] FindByApp(string? app)
    {
        return [.. catalog.Enumerate().Where(window => window.Kind == WindowKind.Window && window.IsApp(app))];
    }

    private WindowInfo? FindMainWindow(string? app)
    {
        if (string.IsNullOrWhiteSpace(app))
        {
            throw new ToolException(ToolErrors.InvalidArguments, "window is missing. Get its id from list_windows.");
        }

        return FindByApp(app) switch
        {
            [] => null,
            [var only] => only,
            var several => throw new ToolException(
                ToolErrors.AmbiguousWindow,
                $"Pass one of these as window:\n{string.Join('\n', several.Select(window => window.Describe()))}")
        };
    }
}
