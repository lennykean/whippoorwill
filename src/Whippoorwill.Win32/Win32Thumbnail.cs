using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.StationsAndDesktops;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Whippoorwill.Win32;

/// <summary>Briefly signals a taskbar preview to wake covered Chromium windows.</summary>
/// <remarks>End the preview independently of capture. It affects every covered Chromium window.</remarks>
internal sealed class Win32Thumbnail(IWindowCatalog catalog) : IDisposable
{
    private const int WarmUpMs = 120;
    private const int IdleMs = 200;
    private const int RetireMs = 500;

    private static readonly Win32OverlayWindow Preview = new("TaskListThumbnailWnd");

    private readonly object _gate = new();
    private Thread? _worker;
    private TaskCompletionSource? _ready;
    private long _requested;
    private bool _disposed;

    public void Dispose()
    {
        Thread? worker;
        lock (_gate)
        {
            _disposed = true;
            worker = _worker;
            if (_ready is not null)
            {
                Monitor.Pulse(_gate);
            }
        }

        worker?.Join(1000);
    }

    internal void RequestFrame(WindowInfo window)
    {
        if (window.Minimized || !catalog.MayHaveStaleFrame(window))
        {
            return;
        }

        Task ready;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            // Concurrent capture requests can share one preview.
            _requested = Stopwatch.GetTimestamp();
            if (_ready is null)
            {
                _ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Monitor.Pulse(_gate);
            }

            ready = _ready.Task;
            if (_worker is null)
            {
                var desktop = PInvoke.GetThreadDesktop(PInvoke.GetCurrentThreadId());
                _worker = new Thread(() => Run(desktop)) { IsBackground = true, Name = "Whippoorwill preview" };

                // The shared worker can outlive the batch that holds the caller's screenshots.
                _worker.UnsafeStart();
            }
        }

        // Chromium sends no acknowledgement. Capture must still work without a preview.
        ready.Wait(500);
    }

    private static bool Show(HWND hwnd, bool visible)
    {
        const SET_WINDOW_POS_FLAGS flags = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE |
            SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE;
        return PInvoke.SetWindowPos(hwnd, default, 0, 0, 0, 0, flags |
            (visible ? SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW : SET_WINDOW_POS_FLAGS.SWP_HIDEWINDOW));
    }

    private void Run(HDESK desktop)
    {
        var hwnd = PInvoke.SetThreadDesktop(desktop) ? Preview.Create(0, 0) : HWND.Null;
        try
        {
            lock (_gate)
            {
                while (hwnd != HWND.Null && !_disposed && _ready is { } ready && Show(hwnd, true))
                {
                    try
                    {
                        WaitForReaders(hwnd, ready);
                    }
                    finally
                    {
                        Show(hwnd, false);
                        _ready = null;
                    }

                    // Keep the handle valid for Chromium's asynchronous class lookup after hide.
                    Monitor.Wait(_gate, RetireMs);
                }

                _ready?.TrySetResult();
                _ready = null;
                _worker = null;
            }
        }
        finally
        {
            if (hwnd != HWND.Null)
            {
                PInvoke.DestroyWindow(hwnd);
            }
        }
    }

    private void WaitForReaders(HWND hwnd, TaskCompletionSource ready)
    {
        Monitor.Wait(_gate, WarmUpMs);

        // Give the first reader the same idle interval as later readers.
        _requested = Stopwatch.GetTimestamp();
        ready.SetResult();
        while (!_disposed)
        {
            var remaining = IdleMs - (int)Stopwatch.GetElapsedTime(_requested).TotalMilliseconds;
            if (remaining <= 0)
            {
                return;
            }

            // Sustained polling can keep a single preview alive.
            while (PInvoke.PeekMessage(out var message, hwnd, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
            {
                PInvoke.DispatchMessage(in message);
            }

            Monitor.Wait(_gate, remaining);
        }
    }
}
