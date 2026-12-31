# Whippoorwill

Background computer-use [MCP](https://modelcontextprotocol.io) server for Windows. It lets AI agents operate desktop apps behind your own windows, without taking over your mouse and keyboard.

It needs the .NET 10 SDK or later, and 64-bit Windows 10 (version 2004) or later. Add it to your MCP client as a stdio server, and `dnx` downloads and runs it without an installation. The command is `cmd`, because `dnx` is a script:

```json
{
  "mcpServers": {
    "whippoorwill": {
      "command": "cmd",
      "args": ["/c", "dnx", "Whippoorwill", "--yes", "mcp"]
    }
  }
}
```

To get the `whip` command as well, install it, and use `whip` in place of `dnx Whippoorwill --yes`:

```powershell
dotnet tool install -g Whippoorwill
```

See the [README on GitHub](https://github.com/lennykean/whippoorwill#readme) for what to expect, the settings, and a Windows installer that needs no .NET.
