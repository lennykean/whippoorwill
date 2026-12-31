using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

using SkiaSharp;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Overlay;

internal sealed class BirdCursorWorker(
    IWin32Platform win32,
    ICursorPositionStore positionStore,
    ICursorSessionRegistry sessionRegistry,
    CursorOptions options,
    ITraceSink trace,
    string session) : IDisposable
{
    private const double MaxStepMs = 50;
    private const double RefreshMs = 500;

    private readonly Lock _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private CursorCue? _pending;
    private Thread? _thread;
    private int _slot;
    private bool _keepAlive;
    private bool _disposed;

    internal SemaphoreSlim Turn { get; } = new(1, 1);

    public void Dispose()
    {
        Thread? thread;
        lock (_gate)
        {
            _disposed = true;
            thread = _thread;
            _wake.Set();
        }

        if (thread is null || thread.Join(TimeSpan.FromSeconds(2)))
        {
            _wake.Dispose();
        }
    }

    internal void Show(CursorCue cue)
    {
        lock (_gate)
        {
            _pending?.Visit.Cancel();
            _pending = cue;
            if (_thread is null)
            {
                _thread = new Thread(Run)
                {
                    IsBackground = true,
                    Name = "Whippoorwill cursor",
                    Priority = ThreadPriority.AboveNormal
                };

                // Avoid capturing the first caller's batch and screenshots in the worker's execution context.
                _thread.UnsafeStart();
            }

            _wake.Set();
        }
    }

    internal void KeepAlive()
    {
        lock (_gate)
        {
            _keepAlive = _thread is not null;
        }
    }

    private void Run()
    {
        while (TakePendingOrStop() is { } cue)
        {
            try
            {
                Fly(cue);
            }
            catch (Exception e) when (e is InvalidOperationException or ExternalException or IOException)
            {
                trace.Write("cursor-unavailable", detail: e.GetType().Name);
            }
            finally
            {
                cue.Visit.Cancel();
            }
        }
    }

    private CursorCue? TakePendingOrStop()
    {
        lock (_gate)
        {
            var cue = _pending;
            _pending = null;
            if (cue is not null && !_disposed)
            {
                return cue;
            }

            cue?.Visit.Cancel();
            _thread = null;
            return null;
        }
    }

    private void Fly(CursorCue first)
    {
        using var dpi = win32.EnterPerMonitorDpiAwareness();
        var room = BirdRenderer.TextBounds;
        using var overlay = win32.CreateLayeredOverlay(room.Width, room.Height)
            ?? throw new InvalidOperationException("The overlay window could not be created.");
        var pixels = new SKImageInfo(room.Width, room.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(pixels, overlay.Pixels);
        surface.Canvas.Translate(-room.X, -room.Y);

        var named = session.Length > 0;
        using var lease = sessionRegistry.Acquire(named ? session : "default", _slot);
        _slot = lease.Slot;
        using var bird = new BirdRenderer(options.ShowLabel, named ? lease.Slot : 0);
        using var animator = new BirdCursorAnimator(
            win32.GetMonitorBounds,
            lease.Slot == 0 ? positionStore : null,
            options.Speed,
            options.IdleHideMs,
            IsTargetOccluded);

        animator.Enqueue(first);
        var clock = Stopwatch.StartNew();
        var previousMs = 0.0;
        var refreshDueMs = 0.0;
        string? badge = null;
        while (TryFeed(animator))
        {
            var nowMs = clock.Elapsed.TotalMilliseconds;
            var stepMs = Math.Min(nowMs - previousMs, MaxStepMs);
            previousMs = nowMs;
            if (!animator.TryStep(stepMs, out var pose, out var visit))
            {
                return;
            }

            var refresh = nowMs >= refreshDueMs;
            if (refresh)
            {
                badge = lease.ReadBadge();
                refreshDueMs = nowMs + RefreshMs;
            }

            var part = badge is null && !options.ShowLabel ? BirdRenderer.BirdBounds : room;
            surface.Canvas.Save();
            surface.Canvas.ClipRect(SKRect.Create(part.X, part.Y, part.Width, part.Height));
            surface.Canvas.Clear(SKColors.Transparent);
            bird.Paint(surface.Canvas, in pose, badge);
            surface.Canvas.Restore();
            surface.Flush();
            var place = new PixelPoint(
                (int)Math.Round(pose.Position.X) + part.X,
                (int)Math.Round(pose.Position.Y) + part.Y);
            var source = new PixelRect(part.X - room.X, part.Y - room.Y, part.Width, part.Height);
            if (!overlay.Present(source, place, pose.Opacity) || (refresh && !overlay.BringToFront()))
            {
                trace.Write("cursor-unavailable", detail: "PresentFailed");
                return;
            }

            if (pose.ContactNumber is { } number)
            {
                // UpdateLayeredWindow presents synchronously.
                visit.Touch(number);
            }

            overlay.Wait(_wake, pose.NextDelayMs);
        }
    }

    private bool TryFeed(BirdCursorAnimator animator)
    {
        lock (_gate)
        {
            if (_pending is { } cue)
            {
                animator.Enqueue(cue);
                _pending = null;
            }

            if (_keepAlive)
            {
                animator.KeepAlive();
                _keepAlive = false;
            }

            return !_disposed;
        }
    }

    private bool IsTargetOccluded(nint targetHandle, PixelPoint screenPoint)
    {
        var hit = win32.WindowFromPoint(screenPoint);
        return hit == 0 || win32.GetRootAncestor(hit) != targetHandle;
    }
}
