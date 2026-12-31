<p align="center">
  <img src="docs/bird.png" alt="Whippoorwill bird cursor" width="192" />
</p>

<h1 align="center">Whippoorwill</h1>

<p align="center">
  <strong>Background computer-use MCP server for Windows</strong>
</p>

<p align="center">
  <a href="https://github.com/lennykean/whippoorwill/actions/workflows/build.yml?query=branch%3Amain"><img src="https://github.com/lennykean/whippoorwill/actions/workflows/build.yml/badge.svg?branch=main" alt="Build" /></a>
  <a href="https://www.nuget.org/packages/Whippoorwill"><img src="https://img.shields.io/nuget/v/Whippoorwill" alt="NuGet" /></a>
</p>

Whippoorwill is a computer-use [MCP](https://modelcontextprotocol.io) server for Windows that lets one or more AI agents operate your desktop without taking over your machine. Unlike typical computer-use tools that hijack your mouse and keyboard, Whippoorwill works against background, covered, and minimized apps (restoring minimized windows behind your active work without stealing focus) so you can keep working uninterrupted.

Multiple agents can run side by side, each with its own session, private clipboard, and color-coded cursor. Every click, drag, and edit stays visible as a small whip-poor-will flies unobtrusively across the screen to each target.

## Quick start

Install Whippoorwill, then connect it to your MCP client. It runs on 64-bit Windows 10 (version 2004) or later.

### Install

With the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) or later, you can skip this step: an MCP client can [run Whippoorwill straight from NuGet](#connect-an-mcp-client).

Otherwise, choose one of the two options. Both add the `whip` command to your `PATH`, so open a new terminal afterward.

**Option 1: Windows installer**

[**Download the installer**](https://github.com/lennykean/whippoorwill/releases/latest/download/whippoorwill-win-x64.msi) and run it. It needs neither .NET nor administrator rights, and installs to `%LOCALAPPDATA%\Programs\Whippoorwill`. The installer is not signed, so Windows can show a warning first: choose **More info > Run anyway**. To upgrade, run the installer of the new version. To uninstall, use **Settings > Apps**.

**Option 2: .NET tool**

With the .NET 10 SDK or later:

```powershell
dotnet tool install -g Whippoorwill
```

To upgrade, run `dotnet tool update -g Whippoorwill`. To uninstall, run `dotnet tool uninstall -g Whippoorwill`.

Close your MCP clients before you update the .NET tool or uninstall, because they keep `whip` running. The Windows installer can upgrade while they are open, and they use the new version after a restart. Your settings in `%LOCALAPPDATA%\Whippoorwill` are kept.

You can also [build from source](docs/development.md#build-test-and-publish).

### Connect an MCP client

`whip mcp` starts the stdio MCP server. `dnx` comes with the .NET SDK and, like `npx`, downloads and runs the newest version without an installation. `dnx` and the .NET tool are scripts, so clients start them through `cmd`.

**Claude Code**

```powershell
# Straight from NuGet, without an installation
claude mcp add -s user whippoorwill -- cmd /c dnx Whippoorwill --yes mcp

# Windows installer
claude mcp add -s user whippoorwill -- whip mcp

# .NET tool
claude mcp add -s user whippoorwill -- cmd /c whip mcp
```

**Other MCP clients (Claude Desktop, Cursor, VS Code, etc.)**

Straight from NuGet, without an installation:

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

With the Windows installer:

```json
{
  "mcpServers": {
    "whippoorwill": {
      "command": "whip",
      "args": ["mcp"]
    }
  }
}
```

With the .NET tool:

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

Restart a client that was open during the installation, or it does not find `whip`.

You can also inspect the tool schemas or run a single tool from the command line with `whip tools` and `whip call`.

## What to expect

- **Visible activity indicator:** Before sending input, the bird flies to the target and marks it with a ring. The ring turns dashed and the bird fades when another window covers the target. The cursor hides after 20 seconds of inactivity by default.
- **Covered and minimized windows:** Agents can read control trees and capture screenshots behind other windows, and can restore or minimize windows without bringing them to the front. For fully covered Chromium windows, Whippoorwill briefly nudges the browser to repaint and warns if the captured frame may still be stale.
- **Multiple agents at once:** Several agents can share the desktop safely. Each named session gets its own colored bird, name badge (when two or more sessions are active), private clipboard, and serialized access to each target window.
- **Framework support and limits:** Win32, WinForms, Chromium/Electron, and Avalonia windows generally accept background input, with some framework-specific caveats. WPF and Tk windows ignore posted input messages and are read-only. Browsers only scroll when the target point is uncovered. Most keyboard shortcuts (such as `Ctrl+S`) require physical keyboard state, though agents can invoke classic Win32 menu bars with the `menu` tool.
- **Working in Chromium while an agent uses another Chromium window:** Sibling windows in the same Chromium process share keyboard focus. While you use one window, Whippoorwill avoids posting raw mouse and keyboard messages to another window of that browser. Instead, it uses page accessibility actions to click supported controls, select text, fill empty or fully selected single-line fields, and move horizontal sliders. It declines right-clicks and arbitrary keystrokes that could interrupt your typing.
- **Foreground notifications:** Some apps still activate themselves in response to input. Whippoorwill watches for this and tells the agent when a window comes to the front.
- **Safety boundaries:** Password fields are never read, and `launch_app` refuses console apps, shells, and script hosts. Windows clipboard tools (`clipboard_*`) are separate from private clipboard tools (`copy`, `cut`, `paste`) so clients can deny OS clipboard access independently.

## Configuration

Configuration is optional. Place a JSON file at `%LOCALAPPDATA%\Whippoorwill\config.json` (JSON comments and trailing commas are supported). Any matching environment variable overrides the file setting.

| JSON key | Environment variable | Default | Values and behavior |
| --- | --- | --- | --- |
| `cursor.speed` | `WHIPPOORWILL_CURSOR_SPEED` | `1` | Bird flight speed multiplier, clamped to `0.1`–`10` |
| `cursor.idleHideMs` | `WHIPPOORWILL_CURSOR_IDLE_HIDE_MS` | `20000` | Idle time in milliseconds before the bird hides, clamped to `500`–`120000` |
| `cursor.showLabel` | `WHIPPOORWILL_CURSOR_LABEL` | `false` | Show the app and action below the bird (`true` or `1`). Replaced by the session name badge whenever multiple agents are active |
| `screenshot.maxDimension` | `WHIPPOORWILL_MAX_IMAGE_DIMENSION` | `1536` | Longest edge of overview screenshots in pixels, clamped to `256`–`16384`. Set to `null` (JSON) or `0` (JSON or env var) for full native resolution |
| `traceDirectory` | `WHIPPOORWILL_TRACE_DIR` | *(off)* | Directory for JSONL diagnostic traces |

Example `%LOCALAPPDATA%\Whippoorwill\config.json`:

```json
{
  "cursor": {
    "speed": 1.5,
    "showLabel": true
  }
}
```

## Development

See the [development guide](docs/development.md) for building, testing, and a high-level overview of the architecture.

## License

MIT License. See [LICENSE](LICENSE) for details.
