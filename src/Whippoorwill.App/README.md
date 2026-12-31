# Whippoorwill

Background computer-use [MCP](https://modelcontextprotocol.io) server for Windows. It lets AI agents operate desktop apps behind your own windows, without taking over your mouse and keyboard.

Add this to your MCP client, and it runs without an installation:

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

Or install the `whip` command, and use `whip` in place of `dnx Whippoorwill --yes`:

```powershell
dotnet tool install -g Whippoorwill
```

Both work on 64-bit Windows 10 (version 2004) or later. `dnx` and `dotnet tool` come with the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) or later. Without it, use the [Windows installer](https://github.com/lennykean/whippoorwill#install).

See the [README on GitHub](https://github.com/lennykean/whippoorwill#readme) for what to expect and the settings.
