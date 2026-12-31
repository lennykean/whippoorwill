<p align="center">
  <img src="docs/bird.png" alt="Whippoorwill bird cursor" width="192" />
</p>

<h1 align="center">Whippoorwill</h1>

<p align="center">
  <strong>Background computer-use MCP server for Windows</strong>
</p>

Whippoorwill is a computer-use [MCP](https://modelcontextprotocol.io) server for Windows that lets one or more AI agents operate your desktop without taking over your machine. Unlike typical computer-use tools that hijack your mouse and keyboard, Whippoorwill works against background, covered, and minimized apps (restoring minimized windows behind your active work without stealing focus) so you can keep working uninterrupted.

Multiple agents can run side by side, each with its own session, private clipboard, and color-coded cursor. Every click, drag, and edit stays visible as a small whip-poor-will flies unobtrusively across the screen to each target.

## Quick start

Whippoorwill ships as a single executable named `whip.exe`. You can download a prebuilt release or build it from source, then register it with your MCP client.

### Requirements

- **To run `whip.exe` (Native AOT release or AOT build):** 64-bit Windows 10 (version 2004) or later. No .NET SDK or Visual Studio installation is required.
- **To build from source:** The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and Visual Studio C++ build tools (**Desktop development with C++** workload) for Native AOT compilation. Without the C++ build tools, you can publish a non-AOT binary that requires the .NET 10 runtime.

### Install or build

**Option 1: Download a release**

Download `whippoorwill-win-x64.zip` from the repository's Releases page and extract `whip.exe` to a local folder, such as `%LOCALAPPDATA%\Whippoorwill\bin\`.

**Option 2: Build from source**

From the root of the repository, publish `whip.exe` to a target folder:

```powershell
dotnet publish src/Whippoorwill.App -c Release -o "$env:LOCALAPPDATA\Whippoorwill\bin"
```

If you do not have the Visual Studio C++ build tools installed, add `-p:PublishAot=false`:

```powershell
dotnet publish src/Whippoorwill.App -c Release -p:PublishAot=false -o "$env:LOCALAPPDATA\Whippoorwill\bin"
```

The non-AOT build behaves identically, but starts more slowly and requires the .NET 10 runtime on the machine.

### Connect an MCP client

**Claude Code**

Register `whip.exe` globally so Claude Code can start it in any project:

```powershell
claude mcp add -s user whippoorwill -- "$env:LOCALAPPDATA\Whippoorwill\bin\whip.exe" mcp
```

**Other MCP clients (Claude Desktop, Cursor, VS Code, etc.)**

Add a stdio server entry pointing to `whip.exe` with the `mcp` subcommand (running `whip.exe` with no arguments also starts the stdio MCP server):

```json
{
  "mcpServers": {
    "whippoorwill": {
      "command": "C:\\Users\\<you>\\AppData\\Local\\Whippoorwill\\bin\\whip.exe",
      "args": ["mcp"]
    }
  }
}
```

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
