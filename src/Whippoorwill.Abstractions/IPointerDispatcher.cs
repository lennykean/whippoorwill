using System.Threading;
using System.Threading.Tasks;

namespace Whippoorwill.Abstractions;

/// <summary>Performs pointer actions in client coordinates while the overlay shows their location.</summary>
/// <remarks>
/// Clicks and drags can return a candidate text target. Later input rechecks focus.
/// If dispatch stops after sending part of a gesture, even on cancellation, expect
/// <see cref="ToolErrors.PartialInput"/> and inspect the window before retrying.
/// </remarks>
public interface IPointerDispatcher
{
    /// <summary>Clicks a control or point. A preparatory click for typing must reject known buttons.</summary>
    ValueTask<TextTarget?> ClickAsync(PointerTarget target, PointerClick click, CancellationToken cancellationToken);

    /// <summary>Moves over the target without pressing a button or moving the user's pointer.</summary>
    ValueTask HoverAsync(PointerTarget target, CancellationToken cancellationToken);

    /// <summary>Drags between points in one window over <paramref name="durationMs"/> milliseconds.</summary>
    /// <remarks>A slider may receive a single value change at release and return no text target.</remarks>
    ValueTask<TextTarget?> DragAsync(
        PointerTarget from,
        PointerTarget to,
        int durationMs,
        CancellationToken cancellationToken);

    /// <summary>Scrolls in wheel ticks. Positive values move right on X and down on Y.</summary>
    ValueTask ScrollAsync(PointerTarget target, int ticksX, int ticksY, CancellationToken cancellationToken);
}
