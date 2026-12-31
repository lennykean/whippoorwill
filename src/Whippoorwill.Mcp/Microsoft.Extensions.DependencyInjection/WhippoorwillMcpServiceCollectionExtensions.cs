using System;
using System.Linq;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using Whippoorwill.Abstractions;
using Whippoorwill.Mcp;

#pragma warning disable IDE0130
namespace Microsoft.Extensions.DependencyInjection;
#pragma warning restore IDE0130

/// <summary>MCP server registration for standard input and output.</summary>
public static class WhippoorwillMcpServiceCollectionExtensions
{
    private const string ServerInstructions =
        "Works in windows in the background, next to the person at this computer. No window needs to be activated. " +
        "Call start_session first and pass the session it returns to the tools that take one. Look with " +
        "get_window_state, act by element_index, then look again: sent only means that the program has the input. " +
        "A batch does this in one call: several steps, and get_window_state as the last one. " +
        "x,y are pixels of the window from its top left corner without the frame, never of the screen, or pixels of " +
        "a picture if you pass its screenshot_id. Some programs come to the front when they get input: look again, " +
        "then go on.";

    /// <summary>Exposes the engine's tools through an MCP server over standard input and output.</summary>
    public static IServiceCollection AddWhippoorwillMcp(this IServiceCollection services)
    {
        services.TryAddSingleton<AgentSessions>();
        services.TryAddSingleton(CreateServer);
        return services;
    }

    private static McpServer CreateServer(IServiceProvider services)
    {
        var agents = services.GetRequiredService<AgentSessions>();
        var engine = services.GetRequiredService<IComputerUseEngine>();
        var loggers = services.GetRequiredService<ILoggerFactory>();
        var options = new McpServerOptions
        {
            ServerInfo = new Implementation
            {
                Name = "whippoorwill",
                Version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "0.0.1"
            },
            ServerInstructions = ServerInstructions,
            ToolCollection =
            [
                new StartSessionTool(agents),
                .. engine.Tools.Select(tool => new DesktopTool(tool, engine, agents))
            ]
        };
        return McpServer.Create(new StdioServerTransport(options, loggers), options, loggers, services);
    }
}
