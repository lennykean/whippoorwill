using System;
using System.CommandLine;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Whippoorwill.Abstractions;

namespace Whippoorwill.App.Commands;

internal sealed class CallCommand : Command
{
    private readonly Argument<string> _tool = new("tool") { Description = "Name of the tool." };
    private readonly Option<string> _args = new("--args") { Description = "Arguments as a JSON object." };
    private readonly Option<FileInfo> _argsFile = new("--args-file") { Description = "File with the arguments." };
    private readonly Option<FileInfo> _picture = new("--picture") { Description = "File for the picture, if any." };

    internal CallCommand() : base("call", "Call one tool.")
    {
        Add(_tool);
        Add(_args);
        Add(_argsFile);
        Add(_picture);
        SetAction(ExecuteAsync);
    }

    private static int Fail(string error)
    {
        Console.Error.WriteLine(error);
        return 1;
    }

    private async Task<int> ExecuteAsync(ParseResult parsed, CancellationToken cancellationToken)
    {
        try
        {
            var json = parsed.GetValue(_argsFile) is { } file
                ? await File.ReadAllTextAsync(file.FullName, cancellationToken).ConfigureAwait(false)
                : parsed.GetValue(_args) ?? "{}";
            using var provider = new ServiceCollection().AddWhippoorwill().BuildServiceProvider();
            var result = await provider.GetRequiredService<IComputerUseEngine>()
                .ExecuteAsync(parsed.GetRequiredValue(_tool), JsonElement.Parse(json), cancellationToken)
                .ConfigureAwait(false);
            if (result.Error is not null)
            {
                return Fail(result.Text);
            }

            Console.WriteLine(result.Text);
            if (result.Png is not null && parsed.GetValue(_picture) is { } picture)
            {
                await File.WriteAllBytesAsync(picture.FullName, result.Png, cancellationToken).ConfigureAwait(false);
            }

            return 0;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return Fail(e.Message);
        }
    }
}
