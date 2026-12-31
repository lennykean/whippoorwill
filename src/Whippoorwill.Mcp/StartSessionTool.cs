using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Mcp;

internal sealed class StartSessionTool(AgentSessions agents) : McpServerTool
{
    private const int MaxNameLength = 32;

    public override IReadOnlyList<object> Metadata => [];

    public override Tool ProtocolTool { get; } = new()
    {
        Name = "start_session",
        Description =
            "Give yourself a short name, so that your cursor, clipboard and looks stay apart from those of other " +
            "agents. Call this once, then pass the session it returns to every tool that takes one. Every subagent " +
            "needs a session of its own.",
        Annotations = new ToolAnnotations { ReadOnlyHint = true },
        InputSchema = JsonElement.Parse(
            $$"""
            {
              "type": "object",
              "properties": { "name": { "type": "string", "minLength": 1, "maxLength": {{MaxNameLength}} } },
              "required": ["name"]
            }
            """)
    };

    public override ValueTask<CallToolResult> InvokeAsync(
        RequestContext<CallToolRequestParams> request,
        CancellationToken cancellationToken = default)
    {
        var name = request.Params?.Arguments?.TryGetValue("name", out var value) == true
            ? value.ToString().Trim()
            : string.Empty;
        var result = name.Length is >= 1 and <= MaxNameLength
            ? new ToolResult($"session: {agents.Start(name)}")
            : ToolResult.Fail(ToolErrors.InvalidArguments, $"Pass a name of 1 to {MaxNameLength} characters.");
        return ValueTask.FromResult(result.ToCallToolResult());
    }
}
