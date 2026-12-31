using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Mcp;

internal sealed class DesktopTool(ToolDefinition definition, IComputerUseEngine engine, AgentSessions agents)
    : McpServerTool
{
    private const string Session = "session";

    public override IReadOnlyList<object> Metadata => [];

    public override Tool ProtocolTool { get; } = new()
    {
        Name = definition.Name,
        Description = definition.Description,
        Annotations = new ToolAnnotations { ReadOnlyHint = definition.ReadOnly },
        InputSchema = definition.NeedsSession ? AddSession(definition.InputSchema) : definition.InputSchema
    };

    public override async ValueTask<CallToolResult> InvokeAsync(
        RequestContext<CallToolRequestParams> request,
        CancellationToken cancellationToken = default)
    {
        var arguments = request.Params?.Arguments is { } sent
            ? new Dictionary<string, JsonElement>(sent)
            : [];
        var session = arguments.Remove(Session, out var given) ? given.ToString() : null;
        try
        {
            using var scope = definition.NeedsSession ? agents.Enter(session) : null;
            var type = McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(IDictionary<string, JsonElement>));
            var result = await engine
                .ExecuteAsync(
                    definition.Name, JsonSerializer.SerializeToElement(arguments, type), cancellationToken)
                .ConfigureAwait(false);
            return result.ToCallToolResult();
        }
        catch (ToolException e)
        {
            return ToolResult.Fail(e.Error, e.Detail).ToCallToolResult();
        }
    }

    private static JsonElement AddSession(JsonElement schema)
    {
        var extended = JsonObject.Create(schema)!;
        extended["properties"]![Session] = new JsonObject { ["type"] = "string" };
        return JsonElement.Parse(extended.ToJsonString());
    }
}
