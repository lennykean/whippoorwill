using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class LaunchAppHandler(IAppLauncher launcher) : IToolHandler
{
    private const int MaxAppLength = 260;
    private const int MaxArgumentLength = 2048;

    public ToolDefinition Definition { get; } = new(
        "launch_app",
        "Start an installed program by the name or path of its .exe file, such as mspaint, and wait for its window.",
        ReadOnly: false,
        ToolArguments<LaunchAppRequest>.Schema)
    {
        // Launching needs separate approval and has no target window to lock.
        TakesTurns = false,
        CanBeStep = false
    };

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<LaunchAppRequest>.Read(arguments);
        if (request.App.Length > MaxAppLength ||
            request.App.Any(char.IsControl) ||
            request.Arguments?.All(IsPlainArgument) == false)
        {
            throw new ToolException(
                ToolErrors.InvalidArguments, "The app or an argument is too long or not plain text.");
        }

        var launched = await launcher
            .LaunchAsync(request.App, request.Arguments, request.WaitForWindowMs, cancellationToken)
            .ConfigureAwait(false);
        var window = launched.Window?.Describe() ?? "It has no window yet. Try list_windows later.";
        var foreground = launched.ForegroundChanged ? "\nAnother window came to the front." : string.Empty;
        return new ToolResult(
            $"started {launched.ExecutablePath} as process {launched.ProcessId}\n{window}{foreground}");
    }

    private static bool IsPlainArgument(string? argument)
    {
        return argument?.Length <= MaxArgumentLength && argument.IndexOfAny(['\0', '\r', '\n']) < 0;
    }

    internal sealed record LaunchAppRequest(
        string App,
        IReadOnlyList<string>? Arguments = null,
        [property: Range(0, 10000)] int WaitForWindowMs = 3000);
}
