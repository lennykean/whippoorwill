using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class PressKeyHandler(
    FieldInput fields,
    InputGate inputs,
    IKeyboardDispatcher keyboard) : IToolHandler
{
    public ToolDefinition Definition { get; } = new(
        "press_key",
        "Press one key, such as Enter, Tab, Down, PageDown, F5 or a letter, in the control that you clicked or typed " +
        "into last. Native edit fields support Ctrl+A and Ctrl+Z. A web field selected while another window of " +
        "the browser has focus supports only Ctrl+A.",
        ReadOnly: false,
        ToolArguments<PressKeyRequest>.Schema);

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<PressKeyRequest>.Read(arguments);
        var target = fields.Find(request.Window);
        var cameToFront = await inputs
            .SendAsync(target, () => keyboard.PressKeyAsync(target, request.Key, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return InputReceipt.Create(cameToFront);
    }

    internal sealed record PressKeyRequest(long Window, string Key);
}
