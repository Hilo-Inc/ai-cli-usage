# CLI Usage Widget (Windows 11)

A lightweight native Windows 11 floating desktop widget (.NET 9 WPF + DWM Acrylic) that auto-detects your installed AI CLIs and displays live **5-hour session** and **weekly remaining** usage with reset countdowns.

## Supported CLIs (Auto-Detected)

- **Claude Code (`claude`)** — reads OAuth session from `~/.claude/.credentials.json` and queries Anthropic's OAuth usage endpoint (`five_hour` + `seven_day` + plan tier badge).
- **Codex CLI (`codex`)** — reads OAuth session from `~/.codex/auth.json` and queries ChatGPT's WHAM usage endpoint (`primary_window` 5h + `secondary_window` 7d), with automatic fallback to local `~/.codex/sessions/**/*.jsonl` rate-limit snapshots.
- **Antigravity (`agy`)** — runs `agy usage --json` silently in the background to display both **Gemini** and **Claude & GPT** 5-hour and weekly quota pools.

## Features

- Native Windows 11 **Acrylic** dark glass backdrop with rounded corners (hidden from Alt+Tab and Taskbar)
- Drag anywhere on the header bar to reposition (position persists across restarts)
- **Pin modes**: `Float` (normal), `On Top` (always above windows), or `Desktop` (pinned behind open windows)
- One-click **`Left` / `Used`** toggle for `% remaining` vs `% used`
- **Compact strip** collapse mode for minimal screen footprint
- **System tray icon** & right-click context menu (Refresh, Pin Mode, Auto-Refresh Interval, Start with Windows, Reset Position, Exit)
- Hover any progress bar for exact percentages and local reset timestamps

## Build & Run

```powershell
dotnet build -c Release
.\bin\Release\net9.0-windows\CliUsageWidget.exe
```

Settings are saved to `%LOCALAPPDATA%\CliUsageWidget\settings.json`.
