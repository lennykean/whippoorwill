using System.Text.Json;

namespace Whippoorwill.Abstractions;

/// <summary>Describes a computer-use tool and its request schema.</summary>
/// <param name="Name">The unique tool name.</param>
/// <param name="Description">The description shown to agents.</param>
/// <param name="ReadOnly">MCP read-only hint. Read-only tools skip the input lock by default.</param>
/// <param name="InputSchema">The JSON schema of the tool arguments.</param>
public sealed record ToolDefinition(string Name, string Description, bool ReadOnly, JsonElement InputSchema)
{
    /// <summary>Whether this server serializes calls for the same target window.</summary>
    public bool TakesTurns { get; init; } = true;

    /// <summary>Whether a batch can invoke this tool.</summary>
    public bool CanBeStep { get; init; } = true;

    /// <summary>Whether the tool needs the caller's session context.</summary>
    public bool NeedsSession { get; init; } = true;
}
