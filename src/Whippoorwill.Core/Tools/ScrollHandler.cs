using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class ScrollHandler(
    TargetResolver targets,
    InputGate inputs,
    IPointerDispatcher pointer) : IToolHandler
{
    internal enum ScrollDirection
    {
        Up,
        Down,
        Left,
        Right
    }

    public ToolDefinition Definition { get; } = new(
        "scroll",
        "Turn the mouse wheel over a control or point, named as for click. Browsers only scroll where no other " +
        "window covers the point.",
        ReadOnly: false,
        ToolArguments<ScrollRequest>.Schema);

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<ScrollRequest>.Read(arguments);
        var target = targets.Resolve(request);
        var (x, y) = request.Direction switch
        {
            ScrollDirection.Up => (0, -request.Ticks),
            ScrollDirection.Down => (0, request.Ticks),
            ScrollDirection.Left => (-request.Ticks, 0),
            _ => (request.Ticks, 0)
        };
        var cameToFront = await inputs
            .SendAsync(target.Window, () => pointer.ScrollAsync(target, x, y, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return InputReceipt.Create(cameToFront);
    }

    internal sealed record ScrollRequest(
        ScrollDirection Direction,
        [property: Range(1, 24), Description("Steps of the wheel. 3 move about half a page.")] int Ticks = 3)
        : PlaceRequest;
}
