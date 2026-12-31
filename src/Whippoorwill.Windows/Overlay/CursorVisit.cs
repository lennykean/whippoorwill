using System;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Windows.Overlay;

/// <summary>Synchronizes input dispatch with the animation thread's landing, strokes and drag offsets.</summary>
internal sealed class CursorVisit(int landingTimeoutMs = 20000, int strokeTimeoutMs = 1000, Action? onEnd = null)
    : ICursorVisit
{
    private readonly TaskCompletionSource<bool>[] _strokes = [CreateStroke(), CreateStroke(), CreateStroke()];
    private readonly Lock _gate = new();
    private PixelPoint _offset;
    private bool _ended;

    public async ValueTask WaitForStrokeAsync(int number, CancellationToken cancellationToken)
    {
        var timeout = TimeSpan.FromMilliseconds(number == 1 ? landingTimeoutMs : strokeTimeoutMs);
        var struck = false;
        try
        {
            struck = await _strokes[number - 1].Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // A missed stroke and an interrupted flight both leave the cursor unavailable.
        }

        if (!struck)
        {
            throw new ToolException(ToolErrors.CursorUnavailable);
        }
    }

    public void Pull(int offsetX, int offsetY)
    {
        lock (_gate)
        {
            _offset = new PixelPoint(offsetX, offsetY);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_ended)
            {
                return;
            }

            _ended = true;
        }

        onEnd?.Invoke();
    }

    internal (PixelPoint Offset, bool Ended) Read()
    {
        lock (_gate)
        {
            return (_offset, _ended);
        }
    }

    internal void Touch(int number)
    {
        _strokes[number - 1].TrySetResult(true);
    }

    internal void Cancel()
    {
        foreach (var stroke in _strokes)
        {
            stroke.TrySetResult(false);
        }
    }

    private static TaskCompletionSource<bool> CreateStroke()
    {
        return new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
