using System;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Test.Core;

internal sealed class NoopCursorOverlay : ICursorOverlay
{
    internal Action OnArrival { get; set; } = () => { };

    internal int KeptAlive { get; private set; }

    public ValueTask<ICursorVisit> VisitAsync(PointerTarget target, CursorAct act, CancellationToken cancellationToken)
    {
        OnArrival();
        return ValueTask.FromResult<ICursorVisit>(new NoopVisit());
    }

    public ValueTask BarrelRollAsync(int count, CancellationToken cancellationToken)
    {
        return ValueTask.CompletedTask;
    }

    public void KeepAlive()
    {
        KeptAlive++;
    }

    public bool IsDesktopShared()
    {
        return false;
    }

    private sealed class NoopVisit : ICursorVisit
    {
        public ValueTask WaitForStrokeAsync(int number, CancellationToken cancellationToken)
        {
            return ValueTask.CompletedTask;
        }

        public void Pull(int offsetX, int offsetY)
        {
        }

        public void Dispose()
        {
        }
    }
}
