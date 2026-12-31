using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class CutHandler<TClipboard>(
    FieldInput fields,
    InputGate inputs,
    IKeyboardDispatcher keyboard,
    TClipboard clipboard) : IToolHandler
    where TClipboard : TextClipboard
{
    public ToolDefinition Definition { get; } = new(
        clipboard.IsSystem ? "clipboard_cut" : "cut",
        clipboard.IsSystem
            ? "Cut the selection of the native edit field you clicked last to the clipboard of Windows."
            : "Cut the selection of the native edit field you clicked last to your own clipboard.",
        ReadOnly: false,
        ToolArguments<CutRequest>.Schema)
    {
        CanBeStep = !clipboard.IsSystem
    };

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var target = fields.Find(ToolArguments<CutRequest>.Read(arguments).Window);
        var text = string.Empty;
        try
        {
            var cameToFront = await inputs
                .SendAsync(target, () => keyboard.CutSelectionAsync(target, Save, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            return InputReceipt.Create(cameToFront, $"cut {text.Summarize()}");
        }
        catch (Exception e) when (text.Length > 0 && e is ToolException or OperationCanceledException)
        {
            var destination = clipboard.IsSystem ? "the Windows clipboard" : "your private clipboard";
            var deletion = e is ToolException { Error: ToolErrors.PartialInput }
                ? "Deletion could not be confirmed."
                : "The selection was not deleted.";
            var detail = (e as ToolException)?.Detail;
            var message = $"Copied the selection to {destination}. {deletion}";
            throw new ToolException(ToolErrors.PartialInput, detail is null ? message : $"{message} {detail}");
        }

        void Save(string selected)
        {
            clipboard.Write(selected);
            text = selected;
        }
    }
}
