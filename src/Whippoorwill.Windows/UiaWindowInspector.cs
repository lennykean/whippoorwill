using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;
using Whippoorwill.Windows.Input;

namespace Whippoorwill.Windows;

internal sealed class UiaWindowInspector(
    UiaTree tree,
    IWin32Platform win32,
    WindowHitTester hitTester) : IWindowInspector
{
    private const int MaxAttempts = 10;
    private const int PauseMs = 50;
    private const int MaxVisited = 5000;

    public InspectedControls? InspectControls(
        WindowInfo window,
        InspectionOptions options,
        CancellationToken cancellationToken)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        if (options.IncludeHidden || !TargetClassifier.IsChromiumClass(window.ClassName))
        {
            return Describe(tree.Read(window.Handle, options.MaxDepth, withValues: true), isVisibleOnly: false);
        }

        // The first query can start Chromium's tree construction before the page is available.
        for (var attempt = 1; ; attempt++)
        {
            var found = Describe(tree.ReadVisible(window.Handle, options.MaxDepth), isVisibleOnly: true);
            if (window.Title.Length == 0 || attempt == MaxAttempts || !ShouldRetryPage(found, options))
            {
                return found;
            }

            cancellationToken.WaitHandle.WaitOne(PauseMs);
        }

        InspectedControls? Describe(IEnumerable<(UiaElement Element, int Depth)> elements, bool isVisibleOnly)
        {
            var controls = new List<ControlInfo>();
            var (counted, isCutOff) = (0, false);
            foreach (var (element, depth) in elements)
            {
                cancellationToken.ThrowIfCancellationRequested();
                counted += options.IncludeHidden || !element.IsOffscreen ? 1 : 0;
                if (counted > options.MaxControls || controls.Count == MaxVisited)
                {
                    isCutOff = true;
                    break;
                }

                controls.Add(this.Describe(element, controls.Count, depth, window, options.TextLimit));
            }

            return controls.Count == 0
                ? null
                : new InspectedControls(DropLocatorsOfTwins(controls), isCutOff, isVisibleOnly);
        }
    }

    /// <summary>Retries a missing document only while the requested limits leave room to find it.</summary>
    internal static bool ShouldRetryPage(InspectedControls? found, InspectionOptions options)
    {
        if (options.MaxDepth == 0 || options.MaxControls <= 1)
        {
            return false;
        }

        if (found is null)
        {
            return true;
        }

        // A deep toolbar branch does not limit the depth available in the page pane.
        return !found.IsCutOff && found.Controls.Count < options.MaxControls &&
            (options.MaxDepth > 1 || found.Controls.Count == 1) &&
            !found.Controls.Any(control => control.Role == "Document");
    }

    /// <summary>Discards ambiguous locators for controls sharing a name and role.</summary>
    internal static List<ControlInfo> DropLocatorsOfTwins(List<ControlInfo> controls)
    {
        var counts = controls.CountBy(control => (control.Role, control.Name)).ToDictionary();
        return controls.ConvertAll(control =>
            control.Name.Length > 0 && counts[(control.Role, control.Name)] > 1
                ? control with { Locator = null }
                : control);
    }

    private static string Trim(string value, int limit)
    {
        return value.Length > limit ? $"{value[..limit]}…" : value;
    }

    private ControlInfo Describe(UiaElement element, int index, int depth, WindowInfo window, int textLimit)
    {
        var role = element.Role;
        var name = element.Name;

        // Unnamed controls need a native window handle for reuse.
        var locator = name.Length > 0 || element.Window != 0
            ? new UiaControlLocator(tree, win32, hitTester, element)
            : null;

        // A hyperlink's value repeats its URL.
        var value = role == "Hyperlink" ? null : element.Value;
        return new ControlInfo(
            index,
            depth,
            role,
            Trim(name, textLimit),
            element.AutomationId,
            element.IsEnabled,
            element.IsOffscreen,
            element.GetBounds(window),
            element.ToggleState,
            value is null ? null : Trim(value, textLimit),
            locator,
            element.IsSelected);
    }
}
