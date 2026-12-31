using System.Collections.Generic;
using System.Linq;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

/// <summary>Maps element numbers to controls from one inspection.</summary>
internal sealed class ControlLook(WindowInfo window, IReadOnlyList<ControlInfo> controls, int inputCount)
{
    private readonly Dictionary<int, (PixelRect? Place, IControlLocator? Locator, string Role)> _controls = controls
        .ToDictionary(
            control => control.Index,
            control => (
                control is { Enabled: true, Offscreen: false } ? control.Bounds : null, control.Locator, control.Role));

    internal WindowInfo Window => window;

    internal int InputCount => inputCount;

    internal (PixelRect? Place, IControlLocator? Locator, string? Role) Find(int index)
    {
        return _controls.GetValueOrDefault(index);
    }
}
