using System;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Input;

/// <summary>Reports tool errors or cancellation after the first accepted message as partial input.</summary>
internal sealed class InputSender(IWin32Platform win32)
{
    internal async ValueTask SendAsync(Func<Action<bool>, ValueTask> send)
    {
        // A normal timer tick can add 16 ms to each inter-key delay.
        using var clock = win32.RaiseTimerResolution();
        var started = false;
        try
        {
            await send(EnsurePosted).ConfigureAwait(false);
        }
        catch (Exception e) when (started && e is ToolException or OperationCanceledException)
        {
            throw new ToolException(
                ToolErrors.PartialInput,
                e is ToolException { Detail: { } detail } ? $"Some of the input was sent before this: {detail}" : null);
        }

        void EnsurePosted(bool posted)
        {
            if (!posted)
            {
                throw new ToolException(ToolErrors.InputRejected);
            }

            started = true;
        }
    }
}
