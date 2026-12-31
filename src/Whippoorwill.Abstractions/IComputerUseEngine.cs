using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Whippoorwill.Abstractions;

/// <summary>Dispatches computer-use tool invocations independently of the transport.</summary>
public interface IComputerUseEngine
{
    /// <summary>Tool definitions exposed to the current client.</summary>
    IReadOnlyList<ToolDefinition> Tools { get; }

    /// <summary>Dispatches a tool by name. A default JSON element represents an empty argument object.</summary>
    /// <returns>The tool's output or a structured failure.</returns>
    ValueTask<ToolResult> ExecuteAsync(
        string name,
        JsonElement arguments,
        CancellationToken cancellationToken = default);
}
