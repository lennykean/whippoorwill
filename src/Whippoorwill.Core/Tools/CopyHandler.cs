using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class CopyHandler<TClipboard>(
    FieldInput fields,
    IKeyboardDispatcher keyboard,
    TClipboard clipboard) : IToolHandler
    where TClipboard : TextClipboard
{
    public ToolDefinition Definition { get; } = new(
        clipboard.IsSystem ? "clipboard_copy" : "copy",
        clipboard.IsSystem
            ? "Copy the selection of the field you clicked last, or the given text, to the clipboard of Windows."
            : "Copy the selection of the field you clicked last, or the given text, to your own clipboard, which " +
              "leaves the one of Windows alone.",
        ReadOnly: !clipboard.IsSystem,
        ToolArguments<CopyRequest>.Schema)
    {
        CanBeStep = !clipboard.IsSystem
    };

    public bool NeedsInputTurn(JsonElement arguments)
    {
        return !arguments.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String;
    }

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<CopyRequest>.Read(arguments);
        var text = request.Text ?? await keyboard
            .ReadSelectionAsync(fields.Find(request.Window), cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        clipboard.Write(text);
        return new ToolResult(
            request.Text is null ? $"copied {text.Summarize()}" : $"copied {text.Length} characters");
    }
}
