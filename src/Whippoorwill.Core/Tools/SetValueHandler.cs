using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class SetValueHandler(
    TargetResolver targets,
    InputGate inputs,
    IKeyboardDispatcher keyboard) : IToolHandler
{
    public ToolDefinition Definition { get; } = new(
        "set_value",
        "Replace all text of a native edit field (Win32, WinForms) or a uniquely identified single-line Chromium " +
        "page field. Use type_text for insertion.",
        ReadOnly: false,
        ToolArguments<SetValueRequest>.Schema);

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<SetValueRequest>.Read(arguments);
        var target = targets.Resolve(new PlaceRequest { Window = request.Window, ElementIndex = request.ElementIndex });
        var cameToFront = await inputs
            .SendAsync(
                target.Window,
                () => keyboard.SetValueAsync(target, request.Value, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
        return InputReceipt.Create(cameToFront);
    }

    internal sealed record SetValueRequest(long Window, int ElementIndex, string Value);
}
