using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

internal sealed class FocusOwner(
    UiaElement control,
    SuggestionPanel? results = null,
    UiaElement? nativeEditor = null)
{
    private readonly bool _tookText = control.TakesText;

    internal UiaElement Control => control;

    /// <summary>Native UI Automation identity used to verify the document caret.</summary>
    internal UiaElement? NativeEditor { get; } = nativeEditor ?? (results is null ? null : control);

    internal SuggestionPanel? Results => results;

    /// <summary>Remembers an editor even if the provider later stops reporting text support.</summary>
    internal bool TakesText => results is not null || _tookText || control.TakesText;
}
