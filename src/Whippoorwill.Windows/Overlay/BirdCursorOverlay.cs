using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Overlay;

internal sealed class BirdCursorOverlay(
    IWin32Platform win32,
    ICursorPositionStore positionStore,
    ICursorSessionRegistry sessionRegistry,
    ISessionContext sessions,
    IOptions<WhippoorwillOptions> options,
    ITraceSink trace) : ICursorOverlay, IDisposable
{
    private const int PatienceMs = 20000;

    private readonly CursorOptions _options = options.Value.Cursor;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, BirdCursorWorker> _birds = new(StringComparer.Ordinal);
    private bool _disposed;

    public async ValueTask<ICursorVisit> VisitAsync(
        PointerTarget target,
        CursorAct act,
        CancellationToken cancellationToken)
    {
        var (window, point, click) = (target.Window, target.Point, act.Click);
        var cue = new CursorCue(
            new CursorPoint(window.Left + point.X, window.Top + point.Y),
            $"{window.App}  ·  {act.Name}",
            click?.Count ?? 0,
            click?.IntervalMs ?? CursorCue.NaturalPeckMs,
            click?.BarrelRolls ?? 0,
            Pull: act.Pull,
            TargetHandle: window.Handle);
        return await ShowAsync(cue, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask BarrelRollAsync(int count, CancellationToken cancellationToken)
    {
        var cue = new CursorCue(default, "Barrel roll", BarrelRolls: count, InPlaceRoll: true);
        using var visit = await ShowAsync(cue, cancellationToken).ConfigureAwait(false);
    }

    public void KeepAlive()
    {
        lock (_gate)
        {
            _birds.GetValueOrDefault(sessions.CurrentSession)?.KeepAlive();
        }
    }

    public bool IsDesktopShared()
    {
        return sessionRegistry.HasOtherProcess();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var bird in _birds.Values)
            {
                bird.Dispose();
            }

            _birds.Clear();
        }
    }

    private async ValueTask<CursorVisit> ShowAsync(CursorCue cue, CancellationToken cancellationToken)
    {
        // Serialize visits because each session shares one cursor.
        var bird = GetBird();
        await bird.Turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        var rollsMs = (int)(cue.BarrelRolls * FlightPath.BarrelRollDurationMs / _options.Speed);
        var visit = new CursorVisit(
            PatienceMs + rollsMs, Math.Max(1000, cue.PeckDurationMs * 3), () => bird.Turn.Release());
        try
        {
            bird.Show(cue with { Visit = visit });
            await visit.WaitForStrokeAsync(1, cancellationToken).ConfigureAwait(false);
            return visit;
        }
        catch
        {
            visit.Dispose();
            throw;
        }
    }

    private BirdCursorWorker GetBird()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var session = sessions.CurrentSession;
            if (!_birds.TryGetValue(session, out var bird))
            {
                bird = new BirdCursorWorker(win32, positionStore, sessionRegistry, _options, trace, session);
                _birds.Add(session, bird);
            }

            return bird;
        }
    }
}
