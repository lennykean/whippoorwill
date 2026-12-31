using System;
using System.CommandLine;

using Microsoft.Extensions.DependencyInjection;

using Whippoorwill.Abstractions;

namespace Whippoorwill.App.Commands;

internal sealed class ToolsCommand : Command
{
    internal ToolsCommand()
        : base("tools", "List the tools and their arguments.")
    {
        SetAction(_ =>
        {
            using var provider = new ServiceCollection().AddWhippoorwill().BuildServiceProvider();
            foreach (var tool in provider.GetRequiredService<IComputerUseEngine>().Tools)
            {
                Console.WriteLine($"{tool.Name}: {tool.Description}\n{tool.InputSchema.GetRawText()}\n");
            }
        });
    }
}
