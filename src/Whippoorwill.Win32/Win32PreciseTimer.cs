using System;
using System.ComponentModel;
using System.Threading;

using Microsoft.Win32.SafeHandles;

using Windows.Win32;
using Windows.Win32.Foundation;

namespace Whippoorwill.Win32;

/// <summary>Schedules animation frames at finer intervals than the default system timer tick.</summary>
internal sealed unsafe class Win32PreciseTimer : WaitHandle
{
    private const uint AllAccess = 0x1F0003;

    internal Win32PreciseTimer()
    {
        var timer = PInvoke.CreateWaitableTimerEx(
            null,
            default(PCWSTR),
            PInvoke.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,
            AllAccess);
        SafeWaitHandle = new SafeWaitHandle(timer, ownsHandle: true);
    }

    internal void Start(TimeSpan delay)
    {
        var due = -delay.Ticks;
        if (!PInvoke.SetWaitableTimer(new HANDLE(SafeWaitHandle.DangerousGetHandle()), &due, 0, null, null, false))
        {
            throw new Win32Exception();
        }
    }
}
