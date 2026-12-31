using System.CommandLine;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Server;

namespace Whippoorwill.App.Commands;

internal sealed class McpCommand : Command
{
    internal McpCommand()
        : base("mcp", "Serve the MCP tools over stdio.")
    {
        SetAction((_, token) => RunAsync(token));
    }

    internal static async Task RunAsync(CancellationToken cancellationToken)
    {
        var provider = new ServiceCollection().AddWhippoorwill().AddWhippoorwillMcp().BuildServiceProvider();
        await using (provider.ConfigureAwait(false))
        {
            await provider.GetRequiredService<McpServer>().RunAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
