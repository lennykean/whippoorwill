using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core;

internal interface IToolHandler
{
    ToolDefinition Definition { get; }

    /// <summary>Whether the operation must exclude input from other servers on the same window.</summary>
    bool NeedsInputTurn(JsonElement arguments)
    {
        return !Definition.ReadOnly;
    }

    ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken);
}
