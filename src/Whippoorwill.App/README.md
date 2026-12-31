# Whippoorwill

Background computer-use [MCP](https://modelcontextprotocol.io) server for Windows. It lets AI agents operate desktop apps behind your own windows, without taking over your mouse and keyboard.

This package needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) or later, and 64-bit Windows 10 (version 2004) or later.

To run Whippoorwill without installing it, use `dnx` and add it to your MCP client:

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

To install it, install the global tool:

```powershell
dotnet tool install -g Whippoorwill
```

Then add it to your MCP client:

```json
{
  "mcpServers": {
    "whippoorwill": {
      "command": "cmd",
      "args": ["/c", "whip", "mcp"]
    }
  }
}
```

To install it without the .NET SDK, use the [Windows installer](https://github.com/lennykean/whippoorwill#use-the-windows-installer). It is a native AOT build and has no external dependencies.

See the [README on GitHub](https://github.com/lennykean/whippoorwill#readme) for what to expect and the settings.
