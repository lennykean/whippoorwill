using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

internal interface IKeyboardFocus
{
    /// <summary>Checks the original click for named fields. Untargeted keys may follow focus.</summary>
    ValueTask<bool> HasMovedAsync(bool isNamed, CancellationToken cancellationToken);

    /// <summary>Checks the destination and returns a new focus tracker if an editor opened after the click.</summary>
    ValueTask<IKeyboardFocus?> EnsureCanTypeAsync(
        bool lineBreak,
        bool firstLine,
        CancellationToken cancellationToken);

    /// <summary>Finds the control with focus, to notice when Enter moves it.</summary>
    ValueTask<UiaElement?> FindFocusedAsync(CancellationToken cancellationToken);

    /// <summary>Waits a limited time until another control has focus. False means that it stayed.</summary>
    ValueTask<bool> WaitForMoveAsync(UiaElement? previous, CancellationToken cancellationToken);

    /// <summary>Keeps the same editor while the page processes an edit.</summary>
    IKeyboardFocus AfterEdit();

    /// <summary>Follows a shortcut or arrow key while retaining the original click for named input.</summary>
    IKeyboardFocus AfterPageKey();

    /// <summary>Starts tracking a new destination after Tab, Enter or Escape.</summary>
    IKeyboardFocus AfterNavigation();
}
