using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

/// <summary>Keeps the initial observations and input history for one batch.</summary>
internal sealed class BatchScope : IDisposable
{
    private static readonly AsyncLocal<BatchScope?> Slot = new();

    private readonly BatchScope? _previous = Slot.Value;
    private readonly IReadOnlyDictionary<(string Session, nint Window), ObservedFrame> _frames;
    private readonly HashSet<nint> _known;
    private readonly HashSet<nint> _background;
    private readonly bool _stopOnForegroundChange;
    private readonly Dictionary<nint, SentInput> _sent = [];

    internal BatchScope(
        IReadOnlyList<WindowInfo> windows,
        IReadOnlyDictionary<(string Session, nint Window), ObservedFrame> frames,
        bool stopOnForegroundChange)
    {
        _frames = frames;
        _known = [.. windows.Select(window => window.Handle)];
        _background = [.. windows.Where(window => !window.Foreground).Select(window => window.Handle)];
        _stopOnForegroundChange = stopOnForegroundChange;
        Slot.Value = this;
    }

    internal static BatchScope? Current => Slot.Value;

    /// <summary>Each target window as it appeared before its first input.</summary>
    internal IEnumerable<WindowInfo> Used => _sent.Values.Select(sent => sent.Window);

    internal bool ForegroundChanged { get; private set; }

    internal bool MustStop => ForegroundChanged && _stopOnForegroundChange;

    public void Dispose()
    {
        Slot.Value = _previous;
    }

    /// <summary>Resolves element numbers against the frame from the start of the batch.</summary>
    internal ObservedFrame? FindFrame(string session, WindowInfo window)
    {
        var frame = _frames.GetValueOrDefault((session, window.Handle));
        return frame?.IsOf(window) == true ? frame : null;
    }

    internal (ObservedFrame Frame, RegionView View)? FindPicture(string session, string id)
    {
        return _frames.FindPicture(session, id);
    }

    /// <summary>Checks for delayed activation of earlier targets as well as the next one.</summary>
    internal void NoticeWindows(IReadOnlyList<WindowInfo> windows, WindowInfo next)
    {
        foreach (var window in windows.Where(window => _sent.ContainsKey(window.Handle)).Append(next))
        {
            if (!window.Foreground)
            {
                _background.Add(window.Handle);
            }
            else if (_background.Contains(window.Handle))
            {
                ForegroundChanged = true;
            }
        }
    }

    internal void NoticeInput(WindowInfo window, int inputCount)
    {
        var last = _sent.GetValueOrDefault(window.Handle);
        var others = last?.CountAfter == inputCount - 1 ? last.CountOfOthers : inputCount - 1;
        _sent[window.Handle] = new SentInput(last?.Window ?? window, others, inputCount);
    }

    internal bool SentLastInput(nint window, int inputCount)
    {
        return _sent.GetValueOrDefault(window)?.CountAfter == inputCount;
    }

    internal bool SentAllInputSince(ObservedFrame frame, int inputCount)
    {
        var window = frame.Window.Handle;
        return SentLastInput(window, inputCount) && frame.InputCount >= _sent[window].CountOfOthers;
    }

    internal WindowInfo[] FindOpened(IReadOnlyList<WindowInfo> windows)
    {
        return
        [
            .. windows.Where(window =>
                window.Kind != WindowKind.Tooltip &&
                !_known.Contains(window.Handle) &&
                Used.Any(window.IsRelatedTo))
        ];
    }

    /// <summary>Tracks input versions for one window in the batch.</summary>
    /// <param name="Window">The window before the first input.</param>
    /// <param name="CountOfOthers">The latest input version attributable to another caller.</param>
    /// <param name="CountAfter">The version after the batch's last input.</param>
    private sealed record SentInput(WindowInfo Window, int CountOfOthers, int CountAfter);
}
