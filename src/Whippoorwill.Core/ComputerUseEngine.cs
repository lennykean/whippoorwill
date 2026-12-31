using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Whippoorwill.Abstractions;
using Whippoorwill.Core.Tools;

namespace Whippoorwill.Core;

internal sealed class ComputerUseEngine : IComputerUseEngine, IDisposable
{
    private readonly Dictionary<string, IToolHandler> _handlers;
    private readonly TargetResolver _targets;
    private readonly IInputShare _share;
    private readonly ICursorOverlay _cursor;
    private readonly ITraceSink _trace;
    private readonly ILogger<ComputerUseEngine> _logger;
    private readonly ConcurrentDictionary<nint, SemaphoreSlim> _windowGates = [];
    private volatile bool _disposed;

    public ComputerUseEngine(
        IEnumerable<IToolHandler> handlers,
        TargetResolver targets,
        IInputShare share,
        ICursorOverlay cursor,
        ITraceSink trace,
        ILogger<ComputerUseEngine> logger)
    {
        _handlers = handlers.ToDictionary(handler => handler.Definition.Name, StringComparer.Ordinal);
        _targets = targets;
        _share = share;
        _cursor = cursor;
        _trace = trace;
        _logger = logger;
        Tools = [.. _handlers.Values.Select(handler => handler.Definition)];
    }

    public IReadOnlyList<ToolDefinition> Tools { get; }

    public async ValueTask<ToolResult> ExecuteAsync(
        string name,
        JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (!_handlers.TryGetValue(name, out var handler))
        {
            return ToolResult.Fail(ToolErrors.UnknownTool);
        }

        if (!handler.Definition.TakesTurns || FindWindow(arguments) is not { } window)
        {
            return await RunAsync(handler, arguments, null, cancellationToken).ConfigureAwait(false);
        }

        // Serialize reads with input so a snapshot cannot capture a half-finished gesture.
        var gate = _windowGates.GetOrAdd(window, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return await RunAsync(handler, arguments, window, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var gate in _windowGates.Values)
        {
            // Let in-flight gestures release their buttons.
            gate.Wait();
            gate.Release();
        }
    }

    /// <summary>Identifies the window to lock before the handler validates the arguments.</summary>
    private nint? FindWindow(JsonElement arguments)
    {
        return _targets.FindWindow(
            long.TryParse(Read("window"), CultureInfo.InvariantCulture, out var window) ? window : null,
            Read("screenshot_id"),
            Read("app"));

        string? Read(string name)
        {
            return arguments.ValueKind == JsonValueKind.Object && arguments.TryGetProperty(name, out var value)
                ? value.ToString()
                : null;
        }
    }

    private async ValueTask<ToolResult> RunAsync(
        IToolHandler handler,
        JsonElement arguments,
        nint? window,
        CancellationToken cancellationToken)
    {
        var name = handler.Definition.Name;
        using var action = _trace.BeginAction(name, window ?? 0);
        _logger.LogDebug("executing tool {Tool}", name);
        _cursor.KeepAlive();
        try
        {
            using var turn = window is { } handle && handler.NeedsInputTurn(arguments)
                ? await _share.EnterAsync(handle, cancellationToken).ConfigureAwait(false)
                : null;
            var result = await handler.ExecuteAsync(arguments, cancellationToken).ConfigureAwait(false);
            action.Complete("ok");
            return result;
        }
        catch (ToolException e)
        {
            action.Complete(e.Error);
            return ToolResult.Fail(e.Error, e.Detail ?? ToolAdvice.For(e.Error));
        }
    }
}
