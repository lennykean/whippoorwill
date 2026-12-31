using System;

using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace Whippoorwill.Win32;

/// <summary>Retains both selection endpoints for later copy and replacement checks.</summary>
internal sealed unsafe class UiaTextRange
{
    private readonly IUIAutomationTextRange* _range;

    internal UiaTextRange(IUIAutomationTextRange* range, string? selectedValue)
    {
        SelectedValue = selectedValue;
        _range = range;
        range->AddRef();
    }

    ~UiaTextRange()
    {
        _range->Release();
    }

    /// <summary>Value observed before Select All. Partial selections use the original range.</summary>
    internal string? SelectedValue { get; }

    internal bool Matches(IUIAutomationTextRange* selection)
    {
        BOOL same;
        var result = _range->Compare(selection, &same);
        GC.KeepAlive(this);
        return result.Succeeded && same;
    }
}
