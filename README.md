# CLI Usage Widget (Windows 11)

A lightweight native Windows 11 floating desktop widget (.NET 9 WPF + DWM Acrylic) that auto-detects your installed AI CLIs and displays live **5-hour session** and **weekly remaining** usage with reset countdowns.

## Supported CLIs (Auto-Detected)

- **Claude Code (`claude`)** — reads OAuth session from `~/.claude/.credentials.json` and queries Anthropic's OAuth usage endpoint (`five_hour` + `seven_day` + plan tier badge).
- **Codex CLI (`codex`)** — reads OAuth session from `~/.codex/auth.json` and queries ChatGPT's WHAM usage endpoint (`primary_window` 5h + `secondary_window` 7d), with automatic fallback to local `~/.codex/sessions/**/*.jsonl` rate-limit snapshots.
- **Antigravity (`agy`)** — runs `agy usage --json` silently in the background to display both **Gemini** and **Claude & GPT** 5-hour and weekly quota pools.

## Features

- Native Windows 11 **Acrylic** backdrop with rounded corners (hidden from Alt+Tab and Taskbar)
- **In-widget Settings & Themes panel (`⚙`)** with live preview and 8 built-in themes: **Glass**, **Frost**, **Tokyo Night**, **Cyberpunk**, **Forest**, **Ocean**, **Sunset**, and **Nord**
- Drag anywhere on the header bar to reposition (position persists across restarts)
- **Pin modes**: `Float` (normal), `On Top` (always above windows), or `Desktop` (pinned behind open windows)
- One-click **`Left` / `Used`** toggle for `% remaining` vs `% used`
- **Compact strip** collapse mode for minimal screen footprint
- **Taskbar panel** (Windows 11): session % left for each CLI in the free space of the taskbar
  - `›` lasts comfortably until the reset, `››` will be close, `›››` runs out before the reset, with the time until empty; no arrow while idle
  - `wk 8%` appears when 15% or less of the weekly limit is left
  - Hover for details, left-click to show or hide the full widget, right-click for the menu
  - Hides for fullscreen apps, and while Start is open because Windows then raises the taskbar above other windows
- **System tray icon** & right-click context menu (Settings & Themes, Theme switcher, Refresh, Pin Mode, Auto-Refresh Interval, Start with Windows, Reset Position, Exit)
- Hover any progress bar for exact percentages and local reset timestamps

## Install Pre-Built EXE

1. Download the latest `CliUsageWidget.exe` (or zip archive) from the [Releases](https://github.com/Hilo-Inc/ai-cli-usage/releases) page.
2. Move it to a permanent folder of your choice (for example, `C:\Users\<you>\AppData\Local\Programs\CliUsageWidget\`).
3. Double-click `CliUsageWidget.exe` to launch.
   - If you downloaded a framework-dependent build and Windows prompts for a runtime, install the [.NET 9 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/9.0).
   - If Windows SmartScreen appears for an unsigned binary, click **More info → Run anyway**.
4. *(Optional)* Click the **`⚙`** icon (or right-click the widget / system tray icon) and enable **Start with Windows**.

## Build from Source

### Prerequisites

- Windows 11 (Windows 10 also works, without native Acrylic/rounded DWM chrome)
- [.NET 9 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)

### Clone, Build & Run

```powershell
git clone https://github.com/Hilo-Inc/ai-cli-usage.git
cd ai-cli-usage
dotnet build -c Release
.\bin\Release\net9.0-windows\CliUsageWidget.exe
```

### Run the Tests

```powershell
dotnet test tests/CliUsageWidget.Tests
```

### Publish a Standalone Single-File EXE

To produce a portable self-contained `CliUsageWidget.exe` that does not require the .NET runtime to be installed on the target machine:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The standalone executable will be output to `bin\Release\net9.0-windows\win-x64\publish\CliUsageWidget.exe`.

## Configuration

Settings (theme, layout, window position, pin mode, display mode, and refresh interval) are saved automatically to:

```text
%LOCALAPPDATA%\CliUsageWidget\settings.json
```
