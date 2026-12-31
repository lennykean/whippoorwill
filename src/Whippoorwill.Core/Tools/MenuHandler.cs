using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Core.Tools;

internal sealed class MenuHandler(WindowResolver windows, InputGate inputs, IMenuBar menus) : IToolHandler
{
    public ToolDefinition Definition { get; } = new(
        "menu",
        "Choose an item from the menu bar of a classic program, such as Notepad, where a menu cannot be clicked in " +
        "the background. Without an item, list them all. Newer programs have no such menu bar: click theirs.",
        ReadOnly: false,
        ToolArguments<MenuRequest>.Schema);

    public async ValueTask<ToolResult> ExecuteAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var request = ToolArguments<MenuRequest>.Read(arguments);
        var window = windows.ResolveForInput(request.Window);
        var items = menus.Read(window);
        if (items.Count == 0)
        {
            throw new ToolException(ToolErrors.UnsupportedAction, "The window has no classic menu bar.");
        }

        if (request.Item is not { } wanted)
        {
            return new ToolResult(string.Join('\n', items.Select(Describe)));
        }

        var item = Find(items, wanted);
        var cameToFront = await inputs
            .SendAsync(window, () => menus.ChooseAsync(window, item, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return InputReceipt.Create(cameToFront);
    }

    /// <summary>Matches menu paths despite variations in separators and trailing ellipses.</summary>
    private static MenuItem Find(IReadOnlyList<MenuItem> items, string wanted)
    {
        var found = items.Where(item => Normalize(item.Path) == Normalize(wanted)).ToArray();
        if (found.Length == 0)
        {
            var path = TrimDots(wanted);
            found = [.. items.Where(item => TrimDots(item.Path) == path)];
        }

        return found switch
        {
            [{ Enabled: true } only] => only,
            [var only] => throw new ToolException(ToolErrors.UnsupportedAction, $"{only.Path} is disabled."),
            [] => throw new ToolException(
                ToolErrors.InvalidArguments, "The menu has no such item. Leave item out to list them all."),
            _ => throw new ToolException(ToolErrors.InvalidArguments, "The menu has several items of that name.")
        };
    }

    private static string Normalize(string path)
    {
        return string.Join('>', path.Split('>', StringSplitOptions.TrimEntries)).ToUpperInvariant();
    }

    private static string TrimDots(string path)
    {
        return string.Join('>', Normalize(path).Split('>').Select(name => name.TrimEnd('.', '…')));
    }

    private static string Describe(MenuItem item)
    {
        var shortcut = item.Shortcut is null ? string.Empty : $" ({item.Shortcut})";
        var isChecked = item.Checked ? " on" : string.Empty;
        return $"{item.Path}{shortcut}{isChecked}{(item.Enabled ? string.Empty : " disabled")}";
    }

    internal sealed record MenuRequest(
        long Window,
        [property: Description("The path, such as File > Save As.")] string? Item = null);
}
