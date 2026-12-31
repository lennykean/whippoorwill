using System;
using System.CommandLine;
using System.Reflection;

namespace Whippoorwill.App.Commands;

internal sealed class VersionCommand : Command
{
    internal VersionCommand()
        : base("version", "Print the application version.")
    {
        Aliases.Add("-v");
        SetAction(_ =>
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.1";
            Console.WriteLine(version);
        });
    }
}
