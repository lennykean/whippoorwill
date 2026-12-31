using System;

namespace Whippoorwill.Windows.Overlay;

internal sealed class LoopedFlightPath
{
    private readonly CursorPoint _start;
    private readonly int _rolls;
    private readonly double _tx;
    private readonly double _ty;
    private readonly double _nx;
    private readonly double _ny;
    private readonly double _legLength;
    private readonly double _radius;
    private readonly double _loopLength;
    private readonly double _loopSign;
    private readonly double _basePitch;

    internal LoopedFlightPath(
        CursorPoint start,
        CursorPoint target,
        double chordLength,
        int direction,
        int rolls,
        Func<double, double, double> chooseLoopSign)
    {
        _start = start;
        _rolls = rolls;
        _tx = (target.X - start.X) / chordLength;
        _ty = (target.Y - start.Y) / chordLength;
        _legLength = chordLength / (rolls + 1);
        _radius = Math.Clamp(_legLength * 0.45, 22.0, FlightPath.BarrelRollRadiusPixels);
        _loopLength = 2.0 * Math.PI * _radius;

        var upX = direction * _ty;
        var upY = -direction * _tx;
        _loopSign = chooseLoopSign(upY, _radius);
        _nx = _loopSign * upX;
        _ny = _loopSign * upY;
        _basePitch = FlightPath.ComputePitch(_tx, _ty);
        TotalLength = chordLength + (rolls * _loopLength);
    }

    internal double TotalLength { get; }

    internal (CursorPoint Position, double Pitch) Evaluate(double distance, double progress)
    {
        var leg = Math.Min(_rolls, (int)(distance / (_legLength + _loopLength)));
        var alongLeg = distance - (leg * (_legLength + _loopLength));
        if (leg < _rolls && alongLeg > _legLength)
        {
            return EvaluateLoop((leg + 1) * _legLength, alongLeg - _legLength);
        }

        var along = (leg * _legLength) + Math.Min(alongLeg, _legLength);
        var flare = leg == _rolls ? 1.0 - FlightPath.Smoothstep(0.88, 1.0, progress) : 1.0;
        return (new CursorPoint(_start.X + (_tx * along), _start.Y + (_ty * along)), _basePitch * flare);
    }

    private (CursorPoint Position, double Pitch) EvaluateLoop(double entry, double alongLoop)
    {
        var theta = alongLoop / _radius;
        var forward = entry + (_radius * Math.Sin(theta));
        var up = _radius * (1.0 - Math.Cos(theta));
        var position = new CursorPoint(
            _start.X + (forward * _tx) + (up * _nx),
            _start.Y + (forward * _ty) + (up * _ny));
        return (position, _basePitch - (_loopSign * theta * 180.0 / Math.PI));
    }
}
