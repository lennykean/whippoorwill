using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Whippoorwill.Abstractions;

/// <summary>Reads and invokes classic menu commands without opening a menu or capturing the keyboard.</summary>
public interface IMenuBar
{
    /// <summary>Lists commands across all menus, returning an empty list for windows without a menu bar.</summary>
    IReadOnlyList<MenuItem> Read(WindowInfo window);

    /// <summary>Dispatches the chosen command after rechecking the menu.</summary>
    ValueTask ChooseAsync(WindowInfo window, MenuItem item, CancellationToken cancellationToken);
}
