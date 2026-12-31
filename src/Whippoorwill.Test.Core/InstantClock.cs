using System;
using System.Threading;

using Moq;

namespace Whippoorwill.Test.Core;

/// <summary>Advances simulated time on each one-shot wait.</summary>
internal sealed class InstantClock(Action onWait, CancellationToken cancellationToken = default) : TimeProvider
{
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp()
    {
        return Interlocked.Read(ref _ticks);
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (period != Timeout.InfiniteTimeSpan)
        {
            return Mock.Of<ITimer>();
        }

        var wasCancelled = cancellationToken.IsCancellationRequested;
        Interlocked.Add(ref _ticks, dueTime.Ticks);
        onWait();

        // Cancellation during onWait already completed the wait.
        if (wasCancelled == cancellationToken.IsCancellationRequested)
        {
            callback(state);
        }

        return Mock.Of<ITimer>();
    }
}
