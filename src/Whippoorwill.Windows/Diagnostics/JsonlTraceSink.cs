using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Whippoorwill.Abstractions;
using Whippoorwill.Win32;

namespace Whippoorwill.Windows.Diagnostics;

internal sealed class JsonlTraceSink : ITraceSink, IDisposable
{
    private readonly IWin32Platform _win32;
    private readonly ILogger<JsonlTraceSink> _logger;
    private readonly string? _directory;
    private readonly Lock _gate = new();
    private readonly AsyncLocal<string?> _action = new();
    private StreamWriter? _file;
    private volatile bool _stopped;

    public JsonlTraceSink(
        IWin32Platform win32,
        IOptions<WhippoorwillOptions> options,
        ILogger<JsonlTraceSink> logger)
    {
        _win32 = win32;
        _logger = logger;
        _directory = options.Value.TraceDirectory;
        _stopped = string.IsNullOrWhiteSpace(_directory);
        if (!_stopped)
        {
            win32.MessageSending += (window, message) => Write("dispatch", window, value: message);
        }
    }

    public ITraceActionScope BeginAction(string tool, nint window)
    {
        if (_stopped)
        {
            return NoopScope.Instance;
        }

        var actionId = Guid.NewGuid().ToString("N");
        var previous = _action.Value;
        _action.Value = actionId;
        Write("begin", window, tool);
        return new ActionScope(this, actionId, previous, window);
    }

    public void Write(string name, nint hwnd = 0, string? detail = null, int? value = null)
    {
        Write(_action.Value, name, hwnd, detail, value);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _stopped = true;
            _file?.Dispose();
            _file = null;
        }
    }

    private void Write(string? action, string name, nint hwnd, string? detail, int? value)
    {
        if (_stopped)
        {
            return;
        }

        var entry = new Entry(
            (long)Stopwatch.GetElapsedTime(0).TotalMicroseconds,
            DateTime.UtcNow,
            "Whippoorwill",
            Environment.ProcessId,
            action,
            name,
            hwnd,
            detail,
            value,
            _win32.GetLastInputTick());
        WriteLine(JsonSerializer.Serialize(entry, TraceJsonContext.Default.Entry));
    }

    private void WriteLine(string line)
    {
        lock (_gate)
        {
            if (_stopped)
            {
                return;
            }

            try
            {
                _file ??= OpenFile();
                _file.WriteLine(line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
                or NotSupportedException)
            {
                _stopped = true;
                _logger.LogWarning(e, "tracing disabled because the trace directory could not be written");
            }
        }
    }

    private StreamWriter OpenFile()
    {
        Directory.CreateDirectory(_directory!);
        var path = Path.Combine(_directory!, $"Whippoorwill-{Environment.ProcessId}-{Guid.NewGuid():N}.jsonl");
        return new StreamWriter(path) { AutoFlush = true };
    }

    /// <summary>Samples foreground changes on a separate thread while a tool call is in progress.</summary>
    private sealed class ActionScope : ITraceActionScope
    {
        private const int SampleIntervalMs = 5;

        private readonly JsonlTraceSink _sink;
        private readonly string _action;
        private readonly string? _previous;
        private readonly nint _window;
        private readonly Timer _timer;
        private readonly Lock _gate = new();
        private string _status = "interrupted";
        private string? _foreground;
        private bool _disposed;

        internal ActionScope(JsonlTraceSink sink, string action, string? previous, nint window)
        {
            _sink = sink;
            _action = action;
            _previous = previous;
            _window = window;
            _timer = new Timer(_ => Sample(), null, 0, SampleIntervalMs);
        }

        public void Complete(string status)
        {
            _status = status;
        }

        public void Dispose()
        {
            _timer.Dispose();
            Sample();
            lock (_gate)
            {
                _disposed = true;
            }

            _sink.Write("end", detail: _status);
            _sink._action.Value = _previous;
        }

        private void Sample()
        {
            lock (_gate)
            {
                var foreground = _sink._win32.IsInFront(_window) ? "target-or-owned" : "other";
                if (!_disposed && _window != 0 && foreground != _foreground)
                {
                    _foreground = foreground;
                    _sink.Write(_action, "foreground-sample", _window, foreground, null);
                }
            }
        }
    }

    private sealed class NoopScope : ITraceActionScope
    {
        internal static readonly NoopScope Instance = new();

        public void Complete(string status)
        {
        }

        public void Dispose()
        {
        }
    }

    internal sealed record Entry(
        long Us,
        DateTime Utc,
        string Source,
        int Pid,
        string? Action,
        string Event,
        long Hwnd,
        string? Detail,
        int? Value,
        uint? InputTick);
}
