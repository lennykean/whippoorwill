using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class ManageWindowHandler(
    WindowResolver windows,
    InputGate inputs,
    IWindowController controller) : IToolHandler
{
    public ToolDefinition Definition { get; } = new(
        "manage_window",
        "Restore, minimize, move, resize or close a window, or send it behind the others, without bringing it to the " +
        "front. The bounds are screen pixels and include the window frame. A window that you close can ask to save.",
        ReadOnly: false,
        ToolArguments<ManageWindowRequest>.Schema);

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<ManageWindowRequest>.Read(arguments);
        var control = new WindowControlRequest(
            request.State, request.Left, request.Top, request.Width, request.Height);
        if (control.HasBounds
            ? request.State is WindowStateAction.Minimize or WindowStateAction.Close
            : request.State is null)
        {
            throw new ToolException(
                ToolErrors.InvalidArguments,
                "Pass a state, bounds, or both. A minimized or closed window has no bounds.");
        }

        var window = windows.ResolveForChange(request.Window);
        var cameToFront = await inputs.SendAsync(window, ApplyAsync, cancellationToken).ConfigureAwait(false);
        return InputReceipt.Create(cameToFront, controller.GetOuterBounds(window) switch
        {
            { } bounds when request.State is not (WindowStateAction.Minimize or WindowStateAction.Close) =>
                $"now at {bounds.X},{bounds.Y} with {bounds.Width}x{bounds.Height}",
            _ => "done"
        });

        ValueTask ApplyAsync()
        {
            controller.Apply(window, control);
            return ValueTask.CompletedTask;
        }
    }

    internal sealed record ManageWindowRequest(
        long Window,
        WindowStateAction? State = null,
        [property: Range(short.MinValue, short.MaxValue)] int? Left = null,
        [property: Range(short.MinValue, short.MaxValue)] int? Top = null,
        [property: Range(100, 16384)] int? Width = null,
        [property: Range(100, 16384)] int? Height = null);
}
