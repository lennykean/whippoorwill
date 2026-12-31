using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class PasteHandler<TClipboard>(
    FieldInput fields,
    IKeyboardDispatcher keyboard,
    TClipboard clipboard) : IToolHandler
    where TClipboard : TextClipboard
{
    public ToolDefinition Definition { get; } = new(
        clipboard.IsSystem ? "clipboard_paste" : "paste",
        $"Like type_text, using {(clipboard.IsSystem ? "the Windows clipboard" : "your private clipboard")}. " +
        "Posted line breaks send Enter and may submit a form. Native edits insert line breaks directly. " +
        "A web selection without keyboard focus accepts only one line.",
        ReadOnly: false,
        ToolArguments<PlaceRequest>.Schema)
    {
        CanBeStep = !clipboard.IsSystem
    };

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<PlaceRequest>.Read(arguments);
        var text = clipboard.Read();
        var cameToFront = await fields
            .SendAsync(request, target => keyboard.PasteTextAsync(target, text, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return InputReceipt.Create(cameToFront);
    }
}
