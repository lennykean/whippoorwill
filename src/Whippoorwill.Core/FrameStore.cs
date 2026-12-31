using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

/// <summary>Stores each session's latest observation per window.</summary>
internal sealed class FrameStore : IDisposable
{
    internal const int MaxFrames = 16;

    internal static readonly TimeSpan PictureLifetime = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(1);

    private readonly ISessionContext _sessions;
    private readonly ITraceSink _trace;
    private readonly TimeProvider _time;
    private readonly ITimer _cleanup;
    private readonly Lock _gate = new();
    private readonly OrderedDictionary<(string Session, nint Window), ObservedFrame> _frames = [];

    public FrameStore(ISessionContext sessions, ITraceSink trace, TimeProvider time)
    {
        _sessions = sessions;
        _trace = trace;
        _time = time;
        _cleanup = time.CreateTimer(_ => DropUnusedPictures(), null, CleanupInterval, CleanupInterval);
    }

    public void Dispose()
    {
        _cleanup.Dispose();
    }

    /// <summary>Releases idle screenshots while retaining control lookups.</summary>
    internal void DropUnusedPictures()
    {
        lock (_gate)
        {
            var unused = _frames.Values
                .Where(frame => frame.HasPixels && _time.GetElapsedTime(frame.LastUsed) >= PictureLifetime)
                .ToArray();
            if (unused.Length == 0)
            {
                return;
            }

            Array.ForEach(unused, frame => frame.DropPictures());
        }

        // An idle server can hold large pixel buffers indefinitely without another allocation.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive);
    }

    /// <summary>Records the input version from before capture so concurrent input invalidates this frame.</summary>
    internal ObservedFrame Store(
        WindowInfo window,
        IReadOnlyList<ControlInfo> controls,
        WindowImage? image,
        int inputCount)
    {
        var seen = (controls.Count > 0, image is not null) switch
        {
            (true, true) => "tree+image",
            (false, true) => "image",
            _ => "tree"
        };
        _trace.Write("observed", window.Handle, seen, controls.Count);
        lock (_gate)
        {
            // A screenshot-only request preserves the previous element numbers.
            var look = controls.Count == 0 && FindOwn(window) is { } last
                ? last.Look
                : new ControlLook(window, controls, inputCount);
            var frame = new ObservedFrame(window, image, look, inputCount)
            {
                LastSeen = image ?? GetLastSeen(window),
                HasLostLastSeen = image is null && HasLostLastSeen(window),
                LastUsed = _time.GetTimestamp()
            };
            _frames.SetNewest((_sessions.CurrentSession, window.Handle), frame, MaxFrames);
            return frame;
        }
    }

    internal BatchScope EnterBatch(IReadOnlyList<WindowInfo> windows, bool stopOnForegroundChange = false)
    {
        lock (_gate)
        {
            return new BatchScope(windows, _frames.ToDictionary(), stopOnForegroundChange);
        }
    }

    internal string AddPicture(ObservedFrame frame, RegionView view)
    {
        lock (_gate)
        {
            return frame.AddPicture(view);
        }
    }

    internal (ObservedFrame Frame, RegionView View)? FindPicture(string id)
    {
        lock (_gate)
        {
            var session = _sessions.CurrentSession;
            var picture = BatchScope.Current?.FindPicture(session, id) ?? _frames.FindPicture(session, id);
            if (picture is { } found)
            {
                found.Frame.LastUsed = _time.GetTimestamp();
            }

            return picture;
        }
    }

    internal ControlLook? FindLook(WindowInfo window)
    {
        lock (_gate)
        {
            var frame = BatchScope.Current is { } batch
                ? batch.FindFrame(_sessions.CurrentSession, window)
                : FindOwn(window);
            return frame?.Look;
        }
    }

    internal WindowImage? GetLastSeen(WindowInfo window)
    {
        lock (_gate)
        {
            if (FindOwn(window) is not { LastSeen: { } image } frame ||
                image.Width != window.Width || image.Height != window.Height)
            {
                return null;
            }

            frame.LastUsed = _time.GetTimestamp();
            return image;
        }
    }

    internal bool HasLostLastSeen(WindowInfo window)
    {
        lock (_gate)
        {
            return FindOwn(window)?.HasLostLastSeen == true;
        }
    }

    internal void SetLastSeen(WindowInfo window, WindowImage image)
    {
        lock (_gate)
        {
            if (FindOwn(window) is { } frame)
            {
                frame.LastSeen = image;
                frame.LastUsed = _time.GetTimestamp();
            }
        }
    }

    private ObservedFrame? FindOwn(WindowInfo window)
    {
        var frame = _frames.GetValueOrDefault((_sessions.CurrentSession, window.Handle));
        return frame?.IsOf(window) == true ? frame : null;
    }
}
