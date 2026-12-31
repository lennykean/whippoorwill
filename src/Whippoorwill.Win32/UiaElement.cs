using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;

using Whippoorwill.Abstractions;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Accessibility;

namespace Whippoorwill.Win32;

/// <summary>Retains the control's COM reference and cached properties across tool calls.</summary>
internal sealed unsafe class UiaElement(IUIAutomationElement* pointer)
{
    private static readonly string[] Roles =
    [
        "Button", "Calendar", "CheckBox", "ComboBox", "Edit", "Hyperlink", "Image", "ListItem", "List", "Menu",
        "MenuBar", "MenuItem", "ProgressBar", "RadioButton", "ScrollBar", "Slider", "Spinner", "StatusBar", "Tab",
        "TabItem", "Text", "ToolBar", "ToolTip", "Tree", "TreeItem", "Custom", "Group", "Thumb", "DataGrid", "DataItem",
        "Document", "SplitButton", "Window", "Pane", "Header", "HeaderItem", "Table", "TitleBar", "Separator",
        "SemanticZoom", "AppBar"
    ];

    ~UiaElement()
    {
        pointer->Release();
    }

    internal IUIAutomationElement* Pointer => pointer;

    internal string Role
    {
        get
        {
            var index = Read<int>(UIA_PROPERTY_ID.UIA_ControlTypePropertyId) -
                (int)UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId;
            return index >= 0 && index < Roles.Length ? Roles[index] : "Custom";
        }
    }

    internal string Name => IsPassword
        ? string.Empty
        : Read<string>(UIA_PROPERTY_ID.UIA_NamePropertyId) ?? string.Empty;

    internal string AutomationId => Read<string>(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId) ?? string.Empty;

    internal bool IsEnabled => Read<bool>(UIA_PROPERTY_ID.UIA_IsEnabledPropertyId);

    internal bool IsOffscreen => Read<bool>(UIA_PROPERTY_ID.UIA_IsOffscreenPropertyId);

    internal bool IsPassword => Read<bool>(UIA_PROPERTY_ID.UIA_IsPasswordPropertyId);

    internal nint Window => Read<int>(UIA_PROPERTY_ID.UIA_NativeWindowHandlePropertyId);

    internal bool IsSelected => Read<bool>(UIA_PROPERTY_ID.UIA_SelectionItemIsSelectedPropertyId);

    internal string? ToggleState => !Read<bool>(UIA_PROPERTY_ID.UIA_IsTogglePatternAvailablePropertyId)
        ? null
        : Read<int>(UIA_PROPERTY_ID.UIA_ToggleToggleStatePropertyId) switch
        {
            0 => "Off",
            1 => "On",
            _ => "Indeterminate"
        };

    internal string? Value => !IsPassword && Read<bool>(UIA_PROPERTY_ID.UIA_IsValuePatternAvailablePropertyId)
        ? Read<string>(UIA_PROPERTY_ID.UIA_ValueValuePropertyId) ?? string.Empty
        : null;

    /// <summary>Chromium exposes the document URL through the value property.</summary>
    internal string? Address => CurrentValue;

    internal string? CurrentValue => IsPassword ? null : ReadCurrent<string>(UIA_PROPERTY_ID.UIA_ValueValuePropertyId);

    internal bool IsSingleLine => ReadCurrent<string>(UIA_PROPERTY_ID.UIA_AriaPropertiesPropertyId)?
        .Split(';').Contains("multiline=false") == true;

    internal bool IsHorizontal => ReadCurrent<int>(UIA_PROPERTY_ID.UIA_OrientationPropertyId) ==
        (int)OrientationType.OrientationType_Horizontal;

    internal bool IsFocusable => ReadCurrent<bool>(UIA_PROPERTY_ID.UIA_IsKeyboardFocusablePropertyId);

    /// <summary>Estimates text support for editors, spinners and editable groups.</summary>
    internal bool TakesText => Role == "Spinner" ||
        ReadCurrent<bool>(UIA_PROPERTY_ID.UIA_IsTextEditPatternAvailablePropertyId) ||
        (Role == "Group" && !ReadCurrent<bool>(UIA_PROPERTY_ID.UIA_ValueIsReadOnlyPropertyId));

    internal bool IsDialog => Role == "Window" ||
        ReadCurrent<int>(UIA_PROPERTY_ID.UIA_LegacyIAccessibleRolePropertyId) == (int)PInvoke.ROLE_SYSTEM_DIALOG ||
        ReadCurrent<string>(UIA_PROPERTY_ID.UIA_AriaRolePropertyId) is "dialog" or "alertdialog";

    /// <summary>Identifies browser date and time fields composed of multiple spinners.</summary>
    internal bool IsDateField =>
        ReadCurrent<int>(UIA_PROPERTY_ID.UIA_LegacyIAccessibleRolePropertyId) == (int)PInvoke.ROLE_SYSTEM_DROPLIST;

    internal static List<UiaElement> TakeAll(IUIAutomationElementArray* array)
    {
        using var scope = new ComScope<IUIAutomationElementArray>(array);
        var count = 0;
        _ = array is null ? default : array->get_Length(&count);
        var elements = new List<UiaElement>(count);
        for (var i = 0; i < count; i++)
        {
            IUIAutomationElement* element;
            array->GetElement(i, &element).ThrowOnFailure();
            elements.Add(new UiaElement(element));
        }

        return elements;
    }

    internal ComScope<T> GetPattern<T>(UIA_PATTERN_ID id)
        where T : unmanaged
    {
        IUnknown* pattern = null;
        _ = pointer->GetCurrentPattern(id, &pattern);
        GC.KeepAlive(this);
        using var scope = new ComScope<IUnknown>(pattern);
        return pattern is not null && pattern->QueryInterface(out T* typed).Succeeded
            ? new ComScope<T>(typed)
            : default;
    }

    internal bool TryInvoke(Action beforeInput)
    {
        using var pattern = GetPattern<IUIAutomationInvokePattern>(UIA_PATTERN_ID.UIA_InvokePatternId);
        if (pattern.Value is null)
        {
            return false;
        }

        beforeInput();
        EnsureSent(pattern.Value->Invoke());
        return true;
    }

    internal bool TrySetText(string value, Action beforeInput)
    {
        using var pattern = GetPattern<IUIAutomationValuePattern>(UIA_PATTERN_ID.UIA_ValuePatternId);
        BOOL readOnly;
        if (pattern.Value is null || pattern.Value->get_CurrentIsReadOnly(&readOnly).Failed || readOnly || IsPassword)
        {
            return false;
        }

        var text = Marshal.StringToBSTR(value);
        try
        {
            beforeInput();
            EnsureSent(pattern.Value->SetValue(new BSTR((char*)text)));
            return true;
        }
        finally
        {
            Marshal.FreeBSTR(text);
        }
    }

    internal bool TrySetRange(double fraction, Action beforeInput)
    {
        using var pattern = GetPattern<IUIAutomationRangeValuePattern>(UIA_PATTERN_ID.UIA_RangeValuePatternId);
        var slider = pattern.Value;
        BOOL readOnly;
        double min, max;
        if (slider is null || slider->get_CurrentIsReadOnly(&readOnly).Failed || readOnly ||
            slider->get_CurrentMinimum(&min).Failed || slider->get_CurrentMaximum(&max).Failed ||
            !double.IsFinite(max - min) || max <= min)
        {
            return false;
        }

        beforeInput();
        EnsureSent(slider->SetValue(min + ((max - min) * fraction)));
        return true;
    }

    internal PixelRect? GetBounds(WindowInfo window)
    {
        RECT rect;
        _ = pointer->get_CachedBoundingRectangle(&rect);
        GC.KeepAlive(this);
        return rect.Width > 0 && rect.Height > 0
            ? new PixelRect(rect.left - window.Left, rect.top - window.Top, rect.Width, rect.Height)
            : null;
    }

    /// <summary>Returns children cached during a full subtree request.</summary>
    internal List<UiaElement> GetCachedChildren()
    {
        IUIAutomationElementArray* children = null;
        _ = pointer->GetCachedChildren(&children);
        GC.KeepAlive(this);
        return TakeAll(children);
    }

    internal ComScope<IUIAutomationTextRangeArray> GetSelection()
    {
        if (IsPassword)
        {
            return default;
        }

        using var text = GetPattern<IUIAutomationTextPattern>(UIA_PATTERN_ID.UIA_TextPatternId);
        IUIAutomationTextRangeArray* ranges;
        return text.Value is not null && text.Value->GetSelection(&ranges).Succeeded
            ? new ComScope<IUIAutomationTextRangeArray>(ranges)
            : default;
    }

    /// <summary>Returns selected text, an empty string for no selection, or null if unavailable.</summary>
    /// <exception cref="ToolException">The selection differs from the expected range.</exception>
    internal string? ReadSelection(int maxLength, UiaTextRange? expected = null)
    {
        using var rangesScope = GetSelection();
        var ranges = rangesScope.Value;
        int count;
        if (ranges is null || ranges->get_Length(&count).Failed)
        {
            return null;
        }

        if (expected is not null && count != 1)
        {
            throw new ToolException(ToolErrors.WindowChanged);
        }

        var selected = new StringBuilder();
        for (var i = 0; i < count && selected.Length < maxLength; i++)
        {
            IUIAutomationTextRange* range;
            if (ranges->GetElement(i, &range).Failed || range is null)
            {
                return null;
            }

            using var rangeScope = new ComScope<IUIAutomationTextRange>(range);
            if (expected is { SelectedValue: null } && !expected.Matches(range))
            {
                throw new ToolException(ToolErrors.WindowChanged);
            }

            if (UiaText.Read(range, maxLength - selected.Length) is not { } part)
            {
                return null;
            }

            selected.Append(part);
        }

        // Chromium can represent Select All with different range endpoints for the same field value.
        var value = selected.ToString();
        if (expected?.SelectedValue is { } original && (value != original || UiaText.ReadField(this) != original))
        {
            throw new ToolException(ToolErrors.WindowChanged);
        }

        return value;
    }

    private static void EnsureSent(HRESULT result)
    {
        if (result.Failed)
        {
            throw new ToolException(
                ToolErrors.PartialInput, "The page did not confirm the action. Look before retrying.");
        }
    }

    private T? ReadCurrent<T>(UIA_PROPERTY_ID property)
    {
        using var value = default(ComVariant);
        _ = pointer->GetCurrentPropertyValue(property, (VARIANT*)&value);
        GC.KeepAlive(this);
        return value.VarType == VarEnum.VT_EMPTY ? default : value.As<T>();
    }

    private T? Read<T>(UIA_PROPERTY_ID property)
    {
        using var value = default(ComVariant);
        _ = pointer->GetCachedPropertyValue(property, (VARIANT*)&value);
        GC.KeepAlive(this);
        return value.As<T>();
    }
}
