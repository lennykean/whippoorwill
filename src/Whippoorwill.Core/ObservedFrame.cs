using System;
using System.Collections.Generic;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

/// <summary>Pairs a window's pixels and element numbers with the input version at capture.</summary>
internal sealed class ObservedFrame(WindowInfo window, WindowImage? image, ControlLook look, int inputCount)
{
    internal const int MaxPictures = 64;

    private readonly OrderedDictionary<string, RegionView> _pictures = [];
    private WindowImage? _image = image;

    internal WindowInfo Window => window;

    internal WindowImage? Image => _image;

    internal ControlLook Look => look;

    internal int InputCount => inputCount;

    internal WindowImage? LastSeen { get; set; }

    internal long LastUsed { get; set; }

    /// <summary>Distinguishes an expired screenshot from one never taken.</summary>
    internal bool HasLostLastSeen { get; set; }

    internal bool HasPixels => _image is not null || LastSeen is not null;

    internal bool IsOf(WindowInfo other)
    {
        return window.Handle == other.Handle && window.ProcessId == other.ProcessId;
    }

    /// <summary>Assigns a separate ID to each crop or zoom of the captured pixels.</summary>
    internal string AddPicture(RegionView view)
    {
        var id = Guid.NewGuid().ToString("N")[..8];
        _pictures.SetNewest(id, view, MaxPictures);
        return id;
    }

    internal void DropPictures()
    {
        _pictures.Clear();
        HasLostLastSeen |= LastSeen is not null;
        (_image, LastSeen) = (null, null);
    }

    internal RegionView? FindPicture(string id)
    {
        return _pictures.GetValueOrDefault(id);
    }
}
