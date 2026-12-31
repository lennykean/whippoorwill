using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

using Whippoorwill.Abstractions;

using Windows.Win32.Foundation;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Accessibility;

using static Windows.Win32.UI.Accessibility.TextPatternRangeEndpoint;

namespace Whippoorwill.Win32;

/// <summary>Resolves and selects text ranges in a document, including when another window covers it.</summary>
internal static unsafe class UiaText
{
    internal static UiaElement? FindAt(UiaElement document, PixelPoint point, UiaTree tree)
    {
        using var text = document.GetPattern<IUIAutomationTextPattern>(UIA_PATTERN_ID.UIA_TextPatternId);
        using var range = At(text.Value, point);
        return EnclosingElement(range.Value, tree);
    }

    /// <summary>Finds the control containing the document's caret or selection without reading the text.</summary>
    internal static UiaElement? FindSelection(UiaElement document, UiaTree tree)
    {
        using var array = document.GetSelection();
        var ranges = array.Value;
        int count;
        IUIAutomationTextRange* range;
        if (ranges is null || ranges->get_Length(&count).Failed || count != 1 ||
            ranges->GetElement(0, &range).Failed)
        {
            return null;
        }

        using var scope = new ComScope<IUIAutomationTextRange>(range);
        return EnclosingElement(range, tree);
    }

    internal static bool? IsRightToLeft(UiaElement document, UiaElement child)
    {
        using var text = document.GetPattern<IUIAutomationTextPattern>(UIA_PATTERN_ID.UIA_TextPatternId);
        IUIAutomationTextRange* range = null;
        _ = text.Value is null ? default : text.Value->RangeFromChild(child.Pointer, &range);
        GC.KeepAlive(child);
        using var scope = new ComScope<IUIAutomationTextRange>(range);
        using var value = default(ComVariant);
        const UIA_TEXTATTRIBUTE_ID direction = UIA_TEXTATTRIBUTE_ID.UIA_TextFlowDirectionsAttributeId;
        if (range is null || range->GetAttributeValue(direction, (VARIANT*)&value).Failed ||
            value.VarType != VarEnum.VT_I4)
        {
            return null;
        }

        return (FlowDirections)value.As<int>() switch
        {
            FlowDirections.FlowDirections_Default => false,
            FlowDirections.FlowDirections_RightToLeft => true,
            _ => null
        };
    }

    /// <summary>Returns the complete field value if it fits within the clipboard limit.</summary>
    internal static string? ReadField(UiaElement element)
    {
        using var text = element.GetPattern<IUIAutomationTextPattern>(UIA_PATTERN_ID.UIA_TextPatternId);
        using var range = At(text.Value, null);
        return ReadField(element, range.Value);
    }

    internal static string? Read(IUIAutomationTextRange* range, int maxLength)
    {
        BSTR part = default;
        try
        {
            return range->GetText(maxLength, &part).Succeeded ? part.AsSpan().ToString() : null;
        }
        finally
        {
            Marshal.FreeBSTR(part);
        }
    }

    /// <summary>Selects all text without endpoints. Equal endpoints place the caret.</summary>
    internal static UiaTextRange? TrySelect(
        UiaElement element,
        Action beforeInput,
        PixelPoint? start = null,
        PixelPoint? end = null)
    {
        using var text = element.GetPattern<IUIAutomationTextPattern>(UIA_PATTERN_ID.UIA_TextPatternId);
        using var first = At(text.Value, start);
        if (first.Value is null)
        {
            return null;
        }

        if (start != end)
        {
            using var last = At(text.Value, end);
            const TextPatternRangeEndpoint left = TextPatternRangeEndpoint_Start;
            const TextPatternRangeEndpoint right = TextPatternRangeEndpoint_End;
            int order;
            if (last.Value is null || first.Value->CompareEndpoints(left, last.Value, left, &order).Failed ||
                order == 0 || first.Value->MoveEndpointByRange(order < 0 ? right : left, last.Value, left).Failed)
            {
                return null;
            }
        }

        var selectedValue = start is null ? ReadField(element, first.Value) : null;
        if (start is null && selectedValue is null)
        {
            throw new ToolException(ToolErrors.UnsupportedInput, "The full field value cannot be verified.");
        }

        beforeInput();
        if (first.Value->Select().Failed)
        {
            throw new ToolException(ToolErrors.PartialInput, "Check the page selection before retrying.");
        }

        return new UiaTextRange(first.Value, selectedValue);
    }

    private static string? ReadField(UiaElement element, IUIAutomationTextRange* range)
    {
        // Empty fields can lack a usable range. Chromium can truncate nonempty values.
        var value = element.CurrentValue;
        if (value is null or "")
        {
            return value;
        }

        var full = range is null ? null : Read(range, ClipboardText.MaxLength + 1);
        return full is { Length: <= ClipboardText.MaxLength } && full.StartsWith(value, StringComparison.Ordinal)
            ? full
            : null;
    }

    private static UiaElement? EnclosingElement(IUIAutomationTextRange* range, UiaTree tree)
    {
        IUIAutomationElement* element;
        return range is not null && range->GetEnclosingElement(&element).Succeeded && element is not null
            ? tree.Refresh(new UiaElement(element))
            : null;
    }

    private static ComScope<IUIAutomationTextRange> At(IUIAutomationTextPattern* text, PixelPoint? point)
    {
        IUIAutomationTextRange* range = null;
        if (text is not null)
        {
            _ = point is { } p
                ? text->RangeFromPoint(new Point(p.X, p.Y), &range)
                : text->get_DocumentRange(&range);
        }

        return new ComScope<IUIAutomationTextRange>(range);
    }
}
