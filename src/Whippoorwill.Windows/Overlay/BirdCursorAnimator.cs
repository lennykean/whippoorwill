using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Windows.Overlay;

internal sealed class BirdCursorAnimator : IDisposable
{
    private const int FrameDelayMs = 4;
    private const double TurnMs = 140.0;
    private const double MaxSwoopMs = 130.0;
    private const double MinFlightPixels = 4.0;
    private const double InitialApproachPixels = 320.0;
    private const double SettleMs = 130;
    private const double LabelHoldMs = 2000;
    private const double OccludedOpacityScale = 0.38;
    private const double OcclusionTransitionMs = 240.0;
    private const double OcclusionPollIntervalMs = 50;

    private readonly Func<PixelPoint, PixelRect> _getMonitorBounds;
    private readonly ICursorPositionStore? _positionStore;
    private readonly Func<nint, PixelPoint, bool>? _isTargetOccluded;
    private readonly double _speed;
    private readonly int _idleHideMs;
    private CursorPoint? _position;
    private double _facing = 1.0;
    private byte _opacity;
    private double _occlusionBlend;
    private bool _targetOccluded;
    private double _occlusionDueMs;
    private double _elapsedMs;
    private double _deltaMs;
    private CursorCue? _pending;
    private CursorCue? _active;
    private IEnumerator<CursorPose>? _routine;
    private bool _canInterrupt = true;
    private bool _keepAlive;

    internal BirdCursorAnimator(
        Func<PixelPoint, PixelRect> getMonitorBounds,
        ICursorPositionStore? positionStore,
        double speed = 1,
        int idleHideMs = 20000,
        Func<nint, PixelPoint, bool>? isTargetOccluded = null)
    {
        _getMonitorBounds = getMonitorBounds;
        _positionStore = positionStore;
        _isTargetOccluded = isTargetOccluded;
        _speed = speed;
        _idleHideMs = idleHideMs;

        if (positionStore?.Load() is { } saved)
        {
            var monitor = getMonitorBounds(saved.Position);
            _position = new CursorPoint(
                Math.Clamp(saved.X, monitor.X, monitor.Right - 1),
                Math.Clamp(saved.Y, monitor.Y, monitor.Bottom - 1));
            _facing = saved.NormalizedDirection;
        }
    }

    private int Direction => _facing < 0 ? -1 : 1;

    public void Dispose()
    {
        _pending?.Visit.Cancel();
        _active?.Visit.Cancel();
        _routine?.Dispose();
        if (_position is { } position)
        {
            _positionStore?.Save(
                new CursorSnapshot((int)Math.Round(position.X), (int)Math.Round(position.Y), Direction));
        }
    }

    internal void Enqueue(CursorCue cue)
    {
        _pending?.Visit.Cancel();
        _pending = cue;
        _keepAlive = false;
    }

    internal void KeepAlive()
    {
        _keepAlive = true;
    }

    internal bool TryStep(double deltaMs, out CursorPose pose, [NotNullWhen(true)] out CursorVisit? visit)
    {
        _deltaMs = deltaMs;
        _elapsedMs += deltaMs;
        if (_canInterrupt)
        {
            StartPending();
        }

        while (_active is { } cue)
        {
            UpdateOcclusion(cue);
            if (_routine!.MoveNext())
            {
                pose = _routine.Current;
                visit = cue.Visit;
                _canInterrupt = pose.CanInterrupt;
                return true;
            }

            _active = null;
            _canInterrupt = true;
            StartPending();
        }

        pose = default;
        visit = null;
        return false;
    }

    private void StartPending()
    {
        if (_pending is not { } cue)
        {
            return;
        }

        _active?.Visit.Cancel();
        _routine?.Dispose();
        _routine = Animate(cue).GetEnumerator();
        _active = cue;
        _pending = null;
        _canInterrupt = false;

        CheckOcclusion(cue);
        if (_opacity == 0)
        {
            _occlusionBlend = _targetOccluded ? 1.0 : 0.0;
        }
    }

    private IEnumerable<CursorPose> Animate(CursorCue cue)
    {
        var action = cue switch
        {
            { InPlaceRoll: true } => RollInPlace(cue),
            { Pull: { } pull } => FlyTo(cue).Concat(HoldAndPull(cue, pull)),
            _ => FlyTo(cue).Concat(Land(cue))
        };
        return action.Concat(HoverAndFade(cue));
    }

    /// <summary>Overlaps takeoff with the turn and landing with the first peck.</summary>
    private IEnumerable<CursorPose> FlyTo(CursorCue cue)
    {
        var start = _position ?? EnterFromSide(cue.Target);
        var distance = double.Hypot(cue.Target.X - start.X, cue.Target.Y - start.Y);
        var isShort = distance < MinFlightPixels;
        var rollsMs = cue.BarrelRolls * FlightPath.BarrelRollDurationMs;
        var durationMs = (FlightPath.ComputeDurationMs(distance) + rollsMs) / _speed;
        var loops = cue.BarrelRolls == 0
            ? null
            : isShort ? CreateRoll(cue.BarrelRolls, start) : CreateLoops(cue, start, distance);

        var (facing, opacity) = (_facing, _opacity);
        var direction = Math.Abs(cue.Target.X - start.X) < MinFlightPixels
            ? Direction
            : Math.Sign(cue.Target.X - start.X);
        var turnMs = Math.Min(TurnMs / _speed, durationMs / 2);
        var swoopMs = Math.Min(MaxSwoopMs, cue.PeckDurationMs / 2.0);
        for (var elapsedMs = 0.0; elapsedMs < durationMs; elapsedMs += _deltaMs)
        {
            var progress = elapsedMs / durationMs;
            var remainingMs = durationMs - elapsedMs;
            (_position, var pitch) = loops?.Invoke(progress) ?? FlightPath.EvaluateArc(start, cue.Target, progress);
            _facing = double.Lerp(facing, direction, FlightPath.EaseInOutCubic(Math.Min(1.0, elapsedMs / turnMs)));
            _opacity = FlightPath.FadeInOpacity(opacity, elapsedMs);

            yield return Pose(cue) with
            {
                Flying = true,
                FlightPitch = pitch,
                Dip = cue.Pecks > 0 && remainingMs < swoopMs ? FlightPath.ComputeDip(remainingMs / swoopMs / 2) : 0
            };
        }

        (_position, _facing, _opacity) = (cue.Target, direction, 255);
    }

    private IEnumerable<CursorPose> RollInPlace(CursorCue cue)
    {
        var primary = _getMonitorBounds(new PixelPoint(0, 0));
        var origin = _position ?? new CursorPoint(primary.Center.X, primary.Center.Y);
        var roll = CreateRoll(cue.BarrelRolls, origin);
        var durationMs = cue.BarrelRolls * FlightPath.BarrelRollDurationMs / _speed;
        var opacity = _opacity;
        for (var elapsedMs = 0.0; elapsedMs < durationMs; elapsedMs += _deltaMs)
        {
            (_position, var pitch) = roll(elapsedMs / durationMs);
            _opacity = FlightPath.FadeInOpacity(opacity, elapsedMs);

            yield return Pose(cue) with { Flying = true, FlightPitch = pitch };
        }

        (_position, _opacity) = (origin, 255);
        yield return Pose(cue) with { Hovering = true, ContactNumber = 1 };
    }

    private IEnumerable<CursorPose> Land(CursorCue cue)
    {
        var contacts = Math.Max(1, cue.Pecks);
        var landingMs = ((contacts - 1) * cue.PeckDurationMs) + SettleMs;
        var contact = 0;
        for (var landedMs = 0.0; landedMs < landingMs || contact < contacts; landedMs += _deltaMs)
        {
            int? touched = null;
            if (contact < contacts && landedMs >= contact * cue.PeckDurationMs)
            {
                // Draw the contact frame even if a timer tick skipped past it.
                landedMs = contact * cue.PeckDurationMs;
                contact++;
                touched = contact;
            }

            var strokes = landedMs / cue.PeckDurationMs;
            yield return Pose(cue) with
            {
                Dip = cue.Pecks > 0 && strokes < contacts - 0.5 ? FlightPath.ComputeDip(strokes) : 0,
                ContactNumber = touched,
                CanInterrupt = contact == contacts
            };
        }
    }

    /// <summary>Keeps the bill on the drag point while the bird pulls backward.</summary>
    private IEnumerable<CursorPose> HoldAndPull(CursorCue cue, PixelPoint pull)
    {
        var facing = _facing;
        var direction = pull.X > 0 ? -1 : 1;
        var pitch = Math.Clamp(Math.Atan2(-pull.Y, Math.Abs(pull.X)) * 180 / Math.PI, -60, 60);
        var released = false;
        for (var heldMs = 0.0; !released; heldMs += _deltaMs)
        {
            var hold = Math.Min(1.0, heldMs / SettleMs);
            (var offset, released) = cue.Visit.Read();
            _position = new CursorPoint(cue.Target.X + offset.X, cue.Target.Y + offset.Y);
            _facing = double.Lerp(facing, direction, FlightPath.EaseInOutCubic(hold));

            yield return Pose(cue) with
            {
                Hold = hold,
                PullPitch = pitch,
                ContactNumber = heldMs == 0 ? 1 : null
            };
        }

        for (var releasedMs = 0.0; releasedMs < SettleMs; releasedMs += _deltaMs)
        {
            yield return Pose(cue) with { Hold = 1.0 - (releasedMs / SettleMs), PullPitch = pitch };
        }
    }

    private IEnumerable<CursorPose> HoverAndFade(CursorCue cue)
    {
        var labelMs = LabelHoldMs;
        for (var hoveredMs = 0.0; hoveredMs <= _idleHideMs; hoveredMs += _deltaMs)
        {
            if (_keepAlive)
            {
                _keepAlive = false;
                hoveredMs = 0;
            }

            var remainingMs = _idleHideMs - hoveredMs;
            _opacity = FlightPath.FadeOutOpacity(remainingMs);
            var untilNextBeatMs = FlightPath.HoverBeatMs - (int)(_elapsedMs % FlightPath.HoverBeatMs);

            yield return Pose(cue) with
            {
                CanInterrupt = true,
                Hovering = true,
                LabelOpacity = FlightPath.FadeOutOpacity(labelMs),
                NextDelayMs = remainingMs > FlightPath.FadeOutDurationMs ? untilNextBeatMs : FrameDelayMs
            };
            labelMs -= _deltaMs;
        }

        _opacity = 0;
    }

    private CursorPose Pose(CursorCue cue)
    {
        var occlusionScale = 1.0 - ((1.0 - OccludedOpacityScale) * _occlusionBlend);
        return new CursorPose
        {
            Position = _position ?? cue.Target,
            Facing = _facing,
            ElapsedMs = _elapsedMs,
            Pressing = cue.Pecks > 0 || cue.Pull is not null,
            Label = cue.Label,
            Opacity = (byte)Math.Round(_opacity * occlusionScale),
            LabelOpacity = 255,
            NextDelayMs = FrameDelayMs,
            Occluded = _occlusionBlend >= 0.5
        };
    }

    private Func<double, (CursorPoint Position, double Pitch)> CreateRoll(int rolls, CursorPoint origin)
    {
        const double radius = FlightPath.BarrelRollRadiusPixels;
        var direction = Direction;
        var loopSign = ChooseLoopSign(origin, origin, -1.0, radius);
        return progress =>
        {
            var theta = Math.PI * rolls * (1.0 - Math.Cos(Math.PI * progress));
            var position = new CursorPoint(
                origin.X + (direction * radius * Math.Sin(theta)),
                origin.Y - (loopSign * radius * (1.0 - Math.Cos(theta))));
            return (position, -loopSign * theta * 180.0 / Math.PI);
        };
    }

    private Func<double, (CursorPoint Position, double Pitch)> CreateLoops(
        CursorCue cue,
        CursorPoint start,
        double distance)
    {
        var path = new LoopedFlightPath(
            start,
            cue.Target,
            distance,
            Math.Sign(cue.Target.X - start.X) is not 0 and var direction ? direction : Direction,
            cue.BarrelRolls,
            (upY, radius) => ChooseLoopSign(start, cue.Target, upY, radius));
        return progress => path.Evaluate(FlightPath.SmoothCruise(progress) * path.TotalLength, progress);
    }

    private double ChooseLoopSign(CursorPoint start, CursorPoint target, double upY, double radius)
    {
        var middle = new PixelPoint((int)((start.X + target.X) / 2), (int)((start.Y + target.Y) / 2));
        var top = Math.Min(start.Y, target.Y) + (2.0 * radius * upY);
        return top >= _getMonitorBounds(middle).Y + 16.0 ? 1.0 : -1.0;
    }

    private void UpdateOcclusion(CursorCue cue)
    {
        if (_elapsedMs >= _occlusionDueMs)
        {
            CheckOcclusion(cue);
        }

        var maxStep = _deltaMs / OcclusionTransitionMs;
        _occlusionBlend += Math.Clamp((_targetOccluded ? 1.0 : 0.0) - _occlusionBlend, -maxStep, maxStep);
    }

    private void CheckOcclusion(CursorCue cue)
    {
        var sample = cue.Pull is not null && _position is { } position ? position : cue.Target;
        var point = new PixelPoint((int)Math.Round(sample.X), (int)Math.Round(sample.Y));
        _targetOccluded = cue.TargetHandle != 0 && _isTargetOccluded?.Invoke(cue.TargetHandle, point) == true;
        _occlusionDueMs = _elapsedMs + OcclusionPollIntervalMs;
    }

    private CursorPoint EnterFromSide(CursorPoint target)
    {
        var monitor = _getMonitorBounds(new PixelPoint((int)target.X, (int)target.Y));
        _facing = target.X < monitor.Center.X ? -1 : 1;
        var x = target.X - (_facing * InitialApproachPixels);
        return new CursorPoint(Math.Clamp(x, monitor.X, monitor.Right - 1), target.Y);
    }
}
