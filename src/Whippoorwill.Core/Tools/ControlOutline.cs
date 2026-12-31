using System;
using System.Collections.Generic;
using System.Linq;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

/// <summary>Formats the accessibility tree as one indented line per control.</summary>
internal static class ControlOutline
{
    private static readonly HashSet<string> Containers =
        new(StringComparer.Ordinal) { "Pane", "Group", "Custom", "Text", "Separator" };

    internal static IEnumerable<string> Write(InspectedControls? inspected, bool all)
    {
        if (inspected is null)
        {
            yield return "The window does not tell its controls. Use the picture.";
            yield break;
        }

        var above = new Stack<(int Depth, bool IsListed)>();
        foreach (var control in inspected.Controls)
        {
            while (above.TryPeek(out var last) && last.Depth >= control.Depth)
            {
                above.Pop();
            }

            var isListed = (all || !control.Offscreen) && !IsNoise(control);
            if (isListed)
            {
                yield return new string(' ', above.Count(parent => parent.IsListed) * 2) + Describe(control);
            }

            above.Push((control.Depth, isListed));
        }

        var hidden = all ? 0 : inspected.Controls.Count(control => control.Offscreen);
        if (hidden > 0)
        {
            yield return $"{hidden} more are out of view: scroll to them, or pass all_controls.";
        }

        if (inspected.IsVisibleOnly)
        {
            yield return "There can be more out of view: scroll to it, or pass all_controls.";
        }

        if (inspected.IsCutOff)
        {
            yield return all
                ? "Cut off here: the window has more controls."
                : "Cut off here: the window has more controls. Pass all_controls, or use the picture.";
        }
    }

    private static bool IsNoise(ControlInfo control)
    {
        return (Containers.Contains(control.Role) && control.Name.Length == 0 && !HasUsefulId(control)) ||
            (control.Bounds is { Center.Y: < 0 } && !control.Role.StartsWith("Menu", StringComparison.Ordinal));
    }

    /// <summary>Filters out numeric IDs that often just repeat a window handle.</summary>
    private static bool HasUsefulId(ControlInfo control)
    {
        return control.AutomationId.Any(char.IsLetter);
    }

    private static string Describe(ControlInfo control)
    {
        var name = control.Name.Length > 0
            ? $" {control.Name.Quote()}"
            : HasUsefulId(control) ? $" #{control.AutomationId.Quote()}" : string.Empty;
        var hasValue = !string.IsNullOrEmpty(control.Value) && control.Value != control.Name;
        var value = hasValue ? $" ={control.Value!.Quote()}" : string.Empty;
        var toggled = control.ToggleState is { } state ? $" {state.ToLowerInvariant()}" : string.Empty;
        var selected = control.Selected ? " selected" : string.Empty;
        var disabled = control.Enabled ? string.Empty : " disabled";
        var offscreen = control.Offscreen ? " offscreen" : string.Empty;
        var place = control.Bounds is { Center: var center } ? $" @{center.X},{center.Y}" : string.Empty;
        return $"{control.Index} {control.Role}{name}{value}{toggled}{selected}{disabled}{offscreen}{place}";
    }
}
