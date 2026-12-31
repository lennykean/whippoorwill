# Development Guide

## Prerequisites

- **Building and testing:** [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows x64.
- **Publishing a Native AOT binary:** Visual Studio C++ build tools (**Desktop development with C++** workload) in addition to the .NET 10 SDK. The published AOT `whip.exe` runs without the .NET SDK, .NET runtime, or Visual Studio.

## Build, test, and publish

Run from the repository root:

```powershell
dotnet build src/Whippoorwill.slnx -c Release
dotnet test src/Whippoorwill.slnx -c Release
dotnet publish src/Whippoorwill.App -c Release -o $env:TEMP\whippoorwill
```

Without the C++ build tools, publish a non-AOT binary instead (starts more slowly and requires the .NET 10 runtime):

```powershell
dotnet publish src/Whippoorwill.App -c Release -p:PublishAot=false -o $env:TEMP\whippoorwill
```

The solution uses central package management ([Directory.Packages.props](../src/Directory.Packages.props)) and enforces `TreatWarningsAsErrors` with StyleCop, Meziantou, and Roslynator analyzers ([Directory.Build.props](../src/Directory.Build.props)).

## Project structure

| Project | Responsibility |
| --- | --- |
| [Whippoorwill.Abstractions](../src/Whippoorwill.Abstractions) | Domain types (windows, controls, targets, errors, options) and cross-layer service interfaces |
| [Whippoorwill.Core](../src/Whippoorwill.Core) | Engine orchestration, MCP tool handlers, session observations, clipboards, and screenshot cropping/grid rendering |
| [Whippoorwill.Win32](../src/Whippoorwill.Win32) | Sole native interop boundary calling Win32, COM, and UI Automation via CsWin32 bindings ([NativeMethods.txt](../src/Whippoorwill.Win32/NativeMethods.txt)) |
| [Whippoorwill.Windows](../src/Whippoorwill.Windows) | UI Automation inspection, background input dispatch, app launching, JSONL tracing, and the SkiaSharp bird cursor overlay |
| [Whippoorwill.Mcp](../src/Whippoorwill.Mcp) | MCP stdio server setup, `start_session`, and per-session routing |
| [Whippoorwill.App](../src/Whippoorwill.App) | `whip.exe` entrypoint, config/env loading, and CLI subcommands (`mcp`, `call`, `tools`, `version`, `help`) |
| [Whippoorwill.Test.Core](../src/Whippoorwill.Test.Core) | NUnit unit, private-desktop, and Chromium integration tests |

## High-level architecture

- **Request pipeline:** Calls from MCP or the CLI enter `ComputerUseEngine`, which serializes access per target window (both in-process and across server processes), resolves controls or coordinates against the session's observations, dispatches input through the Windows layer, tracks active text targets and foreground changes, and turns `ToolException` errors into structured recovery advice.
- **Observations and batching:** Each session maintains its own control outlines, screenshots (`screenshot_id`), and remembered text targets. Input invalidates stale screenshots and non-reidentifiable controls. Batches execute steps through the same engine while keeping pre-batch observations usable across steps and checking foreground activation once at the end.
- **Background input and browser safety:** Standard controls receive posted Win32 messages or direct edit/menu commands without activating their window. When another window of the same Chromium process is in the foreground, Whippoorwill avoids raw posted input and uses non-focusing UI Automation page actions instead so the user's typing and selection stay intact. For fully covered Chromium windows, Whippoorwill briefly shows a hidden, non-activating preview window so Chromium repaints before capture.
- **Bird cursor and multi-agent state:** Each session gets an isolated cursor overlay, private clipboard, and observation history. Multiple `whip.exe` processes coordinate per-window turns, shared input counters, and cursor slots through `%LOCALAPPDATA%\Whippoorwill\` and a local memory-mapped file.

## Testing

```powershell
# Run the full suite (unit, private-desktop, and browser tests)
dotnet test src/Whippoorwill.slnx -c Release

# Run the browser tests in one browser: chrome, msedge, brave, opera or vivaldi
dotnet test src/Whippoorwill.slnx -c Release --filter "TestCategory=msedge"

# Skip the browser tests
dotnet test src/Whippoorwill.slnx -c Release --filter "TestCategory!=chrome&TestCategory!=msedge&TestCategory!=brave&TestCategory!=opera&TestCategory!=vivaldi"

# Run the one [Explicit] visible-desktop capture test
dotnet test src/Whippoorwill.slnx -c Release --filter "FullyQualifiedName~TryCaptureClientBgrx_CapturesAVisibleWindow"
```

- **Unit tests:** Test `Core` and helpers against in-memory fakes with no real windows.
- **Private-desktop and browser tests:** Tests marked `[PrivateDesktop]` open real Win32, WinForms, or Chromium windows on an isolated, hidden Windows desktop so they do not disturb your desktop. They are skipped automatically if private desktop creation is unavailable.
- **Browsers:** The browser tests run in Chrome, Edge, Brave, Opera, and Vivaldi. Whippoorwill finds each one by its registered path or in `PATH`, so an extracted copy works too. A browser that is not installed is skipped by name, but fails the tests if the environment variable `CI` is `true`, as it is on GitHub, where each browser has its own job.
