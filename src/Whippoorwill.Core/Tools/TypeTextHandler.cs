using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class TypeTextHandler(
    FieldInput fields,
    IKeyboardDispatcher keyboard) : IToolHandler
{
    public ToolDefinition Definition { get; } = new(
        "type_text",
        "Type text without line breaks into the field with this element_index, or at a point named as for click. It " +
        "gets a click first, unless you clicked or typed there last. Without either, type into the field you clicked " +
        "last. In a Chromium page while another window of the same browser is in front, use an empty or fully " +
        "selected single-line field. Use set_value only to replace the entire field.",
        ReadOnly: false,
        ToolArguments<TypeTextRequest>.Schema);

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<TypeTextRequest>.Read(arguments);
        if (request.Text.Length == 0 || request.Text.Any(char.IsControl))
        {
            throw new ToolException(
                ToolErrors.InvalidText, "The text is empty or has control characters. Use paste for line breaks.");
        }

        var cameToFront = await fields
            .SendAsync(
                request,
                target => keyboard.TypeTextAsync(target, request.Text, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
        return InputReceipt.Create(cameToFront);
    }

    internal sealed record TypeTextRequest(string Text) : PlaceRequest;
}
