using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class ClickHandler(
    TargetResolver targets,
    InputGate inputs,
    IPointerDispatcher pointer) : IToolHandler
{
    internal enum ModifierKey
    {
        Ctrl = PointerModifiers.Control,
        Shift = PointerModifiers.Shift
    }

    public ToolDefinition Definition { get; } = new(
        "click",
        "Click a control by element_index, or a point: x,y in window pixels, or x,y or a cell (C2) of the picture " +
        "with this screenshot_id. A click_count of 3 selects the text of a field, so that type_text replaces it.",
        ReadOnly: false,
        ToolArguments<ClickRequest>.Schema);

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<ClickRequest>.Read(arguments);
        var target = targets.Resolve(request, out var last);
        var click = new PointerClick(
            request.MouseButton,
            request.ClickCount,
            request.ClickIntervalMs,
            (request.Modifiers ?? []).Aggregate(PointerModifiers.None, (all, key) => all | (PointerModifiers)key),
            request.BarrelRolls)
        {
            PreviousTarget = target.Locator is null ? null : last
        };
        var cameToFront = await inputs
            .SendAsync(target, () => pointer.ClickAsync(target, click, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return InputReceipt.Create(cameToFront);
    }

    internal sealed record ClickRequest(
        [property: Range(1, 3)] int ClickCount = 1,
        [property: Range(40, 1000)] int ClickIntervalMs = 260,
        PointerButton MouseButton = PointerButton.Left,
        IReadOnlyList<ModifierKey>? Modifiers = null,
        [property: Range(0, 5)] int BarrelRolls = 0) : PlaceRequest;
}
