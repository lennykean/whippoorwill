using System;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class DragHandler(
    TargetResolver targets,
    InputGate inputs,
    IPointerDispatcher pointer) : IToolHandler
{
    private const double UsualPixelsPerSecond = 400;
    private const int ShortestUsualMs = 650;
    private const int LongestMs = 30000;

    public ToolDefinition Definition { get; } = new(
        "drag",
        "Drag from a control or point, named as for click, to another one in the same window or picture. This moves " +
        "sliders, selects text and draws, but cannot drop files or web elements, for which Windows needs a real mouse.",
        ReadOnly: false,
        ToolArguments<DragRequest>.Schema);

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<DragRequest>.Read(arguments);
        var (from, to) = targets.Resolve(request, new PlaceRequest
        {
            ElementIndex = request.ToElementIndex,
            X = request.ToX,
            Y = request.ToY,
            Cell = request.ToCell
        });
        var distance = double.Hypot(to.Point.X - from.Point.X, to.Point.Y - from.Point.Y);
        var durationMs = ComputeDurationMs(distance, request.PixelsPerSecond);
        var cameToFront = await inputs
            .SendAsync(from, () => pointer.DragAsync(from, to, durationMs, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return InputReceipt.Create(cameToFront);
    }

    /// <summary>Applies a minimum drag duration unless the caller supplies a speed.</summary>
    internal static int ComputeDurationMs(double distance, int? pixelsPerSecond)
    {
        var durationMs = pixelsPerSecond is { } speed
            ? distance * 1000 / speed
            : Math.Max(ShortestUsualMs, distance * 1000 / UsualPixelsPerSecond);
        return durationMs <= LongestMs
            ? (int)Math.Ceiling(durationMs)
            : throw new ToolException(ToolErrors.InvalidDrag, "The drag would take longer than 30 seconds.");
    }

    internal sealed record DragRequest(
        int? ToElementIndex = null,
        double? ToX = null,
        double? ToY = null,
        string? ToCell = null,
        [property: Range(1, 100000)] int? PixelsPerSecond = null) : PlaceRequest;
}
