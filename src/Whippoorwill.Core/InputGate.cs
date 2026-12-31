using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

/// <summary>Invalidates observations after input and tracks which session can reuse the text target.</summary>
internal sealed class InputGate(IWindowCatalog catalog, IInputShare share, ISessionContext sessions)
{
    private const int MaxSnapshots = 64;
    private const int MaxWindows = 256;

    private readonly Lock _gate = new();
    private readonly OrderedDictionary<nint, (string Session, TextTarget Target, int Count)> _textTargets = [];
    private readonly OrderedDictionary<(string Session, int ProcessId), IReadOnlyList<WindowInfo>> _windows = [];

    /// <summary>Reports foreground changes immediately for individual calls and at the end of a batch.</summary>
    internal ValueTask<bool> SendAsync(
        PointerTarget target,
        Func<ValueTask<TextTarget?>> send,
        CancellationToken cancellationToken)
    {
        return SendAsync(target.Window, send, cancellationToken);
    }

    internal ValueTask<bool> SendAsync(
        TextTarget target,
        Func<ValueTask<TextTarget?>> send,
        CancellationToken cancellationToken)
    {
        return SendAsync(target.Window, send, cancellationToken);
    }

    internal ValueTask<bool> SendAsync(WindowInfo window, Func<ValueTask> send, CancellationToken cancellationToken)
    {
        return SendAsync(window, SendWithoutKeysAsync, cancellationToken);

        async ValueTask<TextTarget?> SendWithoutKeysAsync()
        {
            await send().ConfigureAwait(false);
            return null;
        }
    }

    internal int Count(nint handle)
    {
        return share.Count(handle);
    }

    internal bool IsCurrent(ObservedFrame frame)
    {
        return Count(frame.Window.Handle) == frame.InputCount;
    }

    /// <summary>Accepts a batch's starting frame until another caller sends input to the window.</summary>
    internal bool IsUsable(ObservedFrame frame)
    {
        return IsCurrent(frame) || BatchScope.Current?.SentAllInputSince(frame, Count(frame.Window.Handle)) == true;
    }

    internal bool IsLastFromThisBatch(nint handle)
    {
        return BatchScope.Current?.SentLastInput(handle, Count(handle)) == true;
    }

    internal TextTarget? FindTextTarget(WindowInfo window)
    {
        lock (_gate)
        {
            if (!_textTargets.TryGetValue(window.Handle, out var entry) ||
                entry.Session != sessions.CurrentSession ||
                entry.Count != Count(window.Handle))
            {
                return null;
            }

            // Title and foreground state can change without moving the caret.
            var clicked = entry.Target.Window with { Title = window.Title, Foreground = window.Foreground };
            return clicked == window ? entry.Target with { Field = entry.Target.Field with { Window = window } } : null;
        }
    }

    internal void RememberTextTarget(TextTarget target)
    {
        lock (_gate)
        {
            var handle = target.Window.Handle;
            _textTargets.SetNewest(handle, (sessions.CurrentSession, target, Count(handle)), MaxWindows);
        }
    }

    internal void ForgetTextTarget(WindowInfo window)
    {
        lock (_gate)
        {
            // A failed attempt must preserve other sessions' targets.
            if (_textTargets.TryGetValue(window.Handle, out var entry) && entry.Session == sessions.CurrentSession)
            {
                _textTargets.Remove(window.Handle);
            }
        }
    }

    /// <summary>Returns this session's window baseline for waits on the target process.</summary>
    internal IReadOnlyList<WindowInfo>? FindWindowsBefore(WindowInfo window)
    {
        lock (_gate)
        {
            return _windows.GetValueOrDefault((sessions.CurrentSession, window.ProcessId));
        }
    }

    internal void SetWindowsBefore(WindowInfo window, IReadOnlyList<WindowInfo> windows)
    {
        lock (_gate)
        {
            _windows.SetNewest((sessions.CurrentSession, window.ProcessId), windows, MaxSnapshots);
        }
    }

    private async ValueTask<bool> SendAsync(
        WindowInfo window,
        Func<ValueTask<TextTarget?>> send,
        CancellationToken cancellationToken)
    {
        var before = catalog.Enumerate();
        TextTarget? next;
        try
        {
            // Dispatchers report partial_input if cancellation interrupts a posted gesture.
            next = await send().ConfigureAwait(false);
        }
        catch (ToolException e) when (e.Error != ToolErrors.PartialInput)
        {
            if (e.Error is ToolErrors.WindowChanged or ToolErrors.KeyboardTargetUnavailable)
            {
                ForgetTextTarget(window);
            }

            throw;
        }
        catch (Exception e) when (e is not OperationCanceledException cancelled ||
            !cancellationToken.IsCancellationRequested || cancelled.CancellationToken != cancellationToken)
        {
            Record(window, before);
            if (await WatchAsync(window, cancellationToken).ConfigureAwait(false))
            {
                var reason = (e as ToolException)?.Detail ?? ToolAdvice.For(ToolErrors.PartialInput);
                throw new ToolException(ToolErrors.PartialInput, $"{reason} The window came to the front.");
            }

            throw;
        }

        Record(window, before);
        var cameToFront = await WatchAsync(window, cancellationToken).ConfigureAwait(false);
        if (next is not null && !cameToFront)
        {
            RememberTextTarget(next);
        }

        return cameToFront;
    }

    private async ValueTask<bool> WatchAsync(WindowInfo window, CancellationToken cancellationToken)
    {
        return BatchScope.Current is null &&
            await catalog.ComesToFrontAsync(window, cancellationToken).ConfigureAwait(false);
    }

    private void Record(WindowInfo window, IReadOnlyList<WindowInfo> before)
    {
        lock (_gate)
        {
            var inputCount = share.Add(window.Handle);
            BatchScope.Current?.NoticeInput(window, inputCount);
            _textTargets.Remove(window.Handle);
            SetWindowsBefore(window, before);
        }
    }
}
