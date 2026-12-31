using System;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

internal static class WindowInfoExtensions
{
    internal static bool IsApp(this WindowInfo window, string? app)
    {
        var name = app?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true ? app[..^4] : app;
        return !string.IsNullOrWhiteSpace(name) && string.Equals(window.App, name, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsRelatedTo(this WindowInfo window, WindowInfo other)
    {
        return window.Owner == other.Handle || window.ProcessId == other.ProcessId || window.IsApp(other.App);
    }

    /// <summary>Formats a single window listing with its handle, title, owner and foreground state.</summary>
    internal static string Describe(this WindowInfo window)
    {
        var title = window.Title.Length > 0 ? $" {window.Title.Quote()}" : string.Empty;
        var kind = window.Kind == WindowKind.Window ? string.Empty : $" {window.Kind.ToString().ToLowerInvariant()}";
        var owner = window.Owner == 0 ? string.Empty : $" of {window.Owner}";
        var state = window switch
        {
            { Minimized: true } => " minimized",
            { Foreground: true } => " in front",
            _ => string.Empty
        };
        return $"{window.Handle} {window.App ?? "?"}{title}{kind}{owner}{state}";
    }
}
