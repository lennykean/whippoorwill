using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class ListWindowsHandler(IWindowCatalog catalog) : IToolHandler
{
    public ToolDefinition Definition { get; } = new(
        "list_windows",
        "List the open windows with their dialogs, menus and tooltips, front to back. Each line starts with the id " +
        "that other tools take as window, then the app and the title.",
        ReadOnly: true,
        ToolArguments<ListWindowsRequest>.Schema)
    {
        NeedsSession = false
    };

    public ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var app = ToolArguments<ListWindowsRequest>.Read(arguments).App;
        var windows = catalog.Enumerate().Where(window => app is null || window.IsApp(app)).ToArray();
        return ValueTask.FromResult(new ToolResult(
            windows.Length == 0 ? "no windows" : string.Join('\n', windows.Select(window => window.Describe()))));
    }

    internal sealed record ListWindowsRequest(string? App = null);
}
