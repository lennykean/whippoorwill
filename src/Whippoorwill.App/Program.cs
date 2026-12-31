using System.CommandLine;

using Whippoorwill.App.Commands;

var root = new RootCommand("Whippoorwill desktop automation")
{
    new McpCommand(),
    new CallCommand(),
    new ToolsCommand(),
    new VersionCommand()
};

root.SetAction((_, token) => McpCommand.RunAsync(token));

var help = new Command("help", "Show command help.");
help.SetAction(_ => root.Parse("--help").Invoke());
root.Add(help);

return await root.Parse(args).InvokeAsync().ConfigureAwait(false);
