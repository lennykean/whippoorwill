using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class HoverHandler(
    TargetResolver targets,
    InputGate inputs,
    IPointerDispatcher pointer) : IToolHandler
{
    public ToolDefinition Definition { get; } = new(
        "hover",
        "Move the pointer over a control or a point.",
        ReadOnly: false,
        ToolArguments<PlaceRequest>.Schema);

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var target = targets.Resolve(ToolArguments<PlaceRequest>.Read(arguments));
        var cameToFront = await inputs
            .SendAsync(target.Window, () => pointer.HoverAsync(target, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return InputReceipt.Create(cameToFront);
    }
}
