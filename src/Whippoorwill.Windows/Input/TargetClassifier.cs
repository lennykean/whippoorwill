using System;

using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

internal static class TargetClassifier
{
    /// <summary>Identifies window classes that rely on physical input state.</summary>
    internal static bool IgnoresMessages(string className)
    {
        return className.StartsWith("HwndWrapper[", StringComparison.Ordinal) ||
            className is "TkTopLevel" or "TkChild";
    }

    /// <summary>Identifies controls where Tab can move focus without changing the window handle.</summary>
    internal static bool HasFieldsWithoutWindows(string className)
    {
        return IsChromiumClass(className) || className.StartsWith("SAL", StringComparison.Ordinal);
    }

    internal static bool IsChromiumClass(string className)
    {
        return className.StartsWith("Chrome_", StringComparison.Ordinal);
    }

    internal static bool IsChromiumWindow(string className)
    {
        return className.StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal);
    }

    /// <summary>Recognizes Chromium windows and embedded views in native hosts.</summary>
    internal static bool IsChromium(string topLevelClassName, string receiverClassName)
    {
        return IsChromiumWindow(topLevelClassName) || IsChromiumClass(receiverClassName);
    }

    internal static bool IsEditor(UiaElement control)
    {
        return control.Role is "Edit" or "ComboBox" or "Spinner" ||
            (control.Role == "Group" && control.IsFocusable && control.TakesText);
    }

    internal static bool IsActionRole(string? role)
    {
        return role is "Button" or "SplitButton" or "CheckBox" or "RadioButton" or "Hyperlink" or "MenuItem";
    }

    internal static bool IsNativeButton(string className)
    {
        return className.Equals("Button", StringComparison.OrdinalIgnoreCase) || IsWinFormsButton(className);
    }

    internal static bool IsWinFormsButton(string className)
    {
        return className.StartsWith("WindowsForms10.Button.", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsStandardEdit(string className)
    {
        return className.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
            className.StartsWith("WindowsForms10.EDIT.", StringComparison.OrdinalIgnoreCase);
    }
}
