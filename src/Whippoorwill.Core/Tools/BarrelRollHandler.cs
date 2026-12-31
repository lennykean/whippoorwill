using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class BarrelRollHandler(ICursorOverlay cursor) : IToolHandler
{
    public ToolDefinition Definition { get; } = new(
        "barrel_roll",
        "Let your cursor celebrate with a barrel roll.",
        ReadOnly: true,
        ToolArguments<BarrelRollRequest>.Schema);

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var count = ToolArguments<BarrelRollRequest>.Read(arguments).Count;
        await cursor.BarrelRollAsync(count, cancellationToken).ConfigureAwait(false);
        return new ToolResult("done");
    }

    internal sealed record BarrelRollRequest([property: Range(1, 5)] int Count = 1);
}
