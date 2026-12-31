# CLI Usage Widget (Windows 11 & macOS)

<p align="center">
  <a href="docs/media/demo.mp4">
    <img src="docs/media/demo.webp" width="540" alt="Demo of the widget on Windows 11: usage cards, the Left / Used toggle, all eight themes and the compact strip">
  </a>
  <br>
  <sub>Shown on Windows 11. <a href="docs/media/demo.mp4">Open the full video</a></sub>
</p>

<p align="center">
  <b>Download:</b>
  <a href="https://github.com/Hilo-Inc/ai-cli-usage/releases/download/v1.2.0/CliUsageWidget.exe">Windows 11 (.exe)</a> ·
  <a href="https://github.com/Hilo-Inc/ai-cli-usage/releases/download/v1.2.0/CliUsageWidget-1.2.0-macos-universal.zip">macOS 13+ (.zip)</a>
</p>

A lightweight native floating desktop widget that auto-detects your installed AI CLIs and displays live **5-hour session** and **weekly remaining** usage with reset countdowns.

| Platform | Implementation | Source |
| --- | --- | --- |
| Windows 11 | .NET 9 WPF + DWM Acrylic | repository root |
| macOS 13+ | Swift (AppKit + SwiftUI), menu bar accessory app | [`macos/`](macos) |

Both apps show the same cards, themes and settings, and use the same `settings.json` format.

## Supported CLIs (Auto-Detected)

- **Claude Code (`claude`)** — reads OAuth session from `~/.claude/.credentials.json` (on macOS, from the login Keychain item `Claude Code-credentials`) and queries Anthropic's OAuth usage endpoint (`five_hour` + `seven_day` + plan tier badge).
- **Codex CLI (`codex`)** — reads OAuth session from `~/.codex/auth.json` and queries ChatGPT's WHAM usage endpoint (`primary_window` 5h + `secondary_window` 7d), with automatic fallback to local `~/.codex/sessions/**/*.jsonl` rate-limit snapshots.
- **Antigravity (`agy`)** — runs `agy usage --json` silently in the background to display both **Gemini** and **Claude & GPT** 5-hour and weekly quota pools.

## Features

- Native translucent backdrop with rounded corners: Windows 11 **Acrylic** (hidden from Alt+Tab and Taskbar) or macOS **vibrancy** (no Dock icon, hidden from Cmd+Tab)
- **In-widget Settings & Themes panel (`⚙`)** with live preview and 8 built-in themes: **Glass**, **Frost**, **Tokyo Night**, **Cyberpunk**, **Forest**, **Ocean**, **Sunset**, and **Nord**
- Drag the header bar (Windows) or any empty part of the widget (macOS) to reposition (position persists across restarts)
- **Pin modes**: `Float` (normal), `On Top` (always above windows), or `Desktop` (pinned behind open windows)
- One-click **`Left` / `Used`** toggle for `% remaining` vs `% used`
- **Compact strip** collapse mode for minimal screen footprint
- **Taskbar panel** (Windows 11): session and weekly usage for each CLI in the free space of the taskbar (`20% / 10%`, session bar above weekly bar), as `% left` or `% used` like the rest of the widget
  - `›` lasts comfortably until the reset, `››` will be close, `›››` runs out before the reset, with the time until empty; no arrow while idle
  - Each percentage and bar turns to the warning color at 35% left and the danger color at 15%
  - Hover for details, left-click to show or hide the full widget, right-click for the menu
  - Hides for fullscreen apps, and while Start is open because Windows then raises the taskbar above other windows
- **Menu bar panel** (macOS): the same gauges, arrows and colors in the menu bar, chosen with the `Menu Bar` layout
  - Hover for details, click to show or hide the full widget, right-click (or Control-click) for the menu
  - Text follows the menu bar's light or dark appearance; when the menu bar is short of room the names become colored dots, then only the CLI closest to running out is shown, then the plain icon
- **Rename or hide CLIs**: give each CLI your own name, or hide it, in Settings; applies to the cards, compact strip, taskbar or menu bar panel, and tray or menu bar tooltip
- **Sessions** (Windows): a second tab lists your saved Claude Code, Codex and Antigravity sessions, newest first, by their saved titles, and resumes one in its own folder with a click
  - Choose the terminal in Settings: `Default`, `Windows Terminal`, `PowerShell` or `Command Prompt`
  - Reads the CLIs' own files only while the tab is open, never changes them and never sends session text anywhere: `~/.claude/projects`, `~/.codex/state_*.sqlite`, `~/.codex/thread_history_*.sqlite`, `~/.codex/session_index.jsonl` and `~/.gemini/antigravity-cli/conversation_summaries.db`
- **System tray icon** (Windows) / **menu bar icon** (macOS) & right-click context menu (Settings & Themes, Theme switcher, Refresh, Sessions on Windows, Pin Mode, Auto-Refresh Interval, Start with Windows / Start at Login, Reset Position, Exit)
- Hover any progress bar for exact percentages and local reset timestamps

## Windows

### Install Pre-Built EXE

1. Download the latest `CliUsageWidget.exe` (or zip archive) from the [Releases](https://github.com/Hilo-Inc/ai-cli-usage/releases) page.
2. Move it to a permanent folder of your choice (for example, `C:\Users\<you>\AppData\Local\Programs\CliUsageWidget\`).
3. Double-click `CliUsageWidget.exe` to launch.
   - If you downloaded a framework-dependent build and Windows prompts for a runtime, install the [.NET 9 Desktop Runtime (x64)](https://dotnet.microsoft.com/en-us/download/dotnet/9.0).
   - If Windows SmartScreen appears for an unsigned binary, click **More info → Run anyway**.
4. *(Optional)* Click the **`⚙`** icon (or right-click the widget / system tray icon) and enable **Start with Windows**.

### Build from Source

#### Prerequisites

- Windows 11 (Windows 10 also works, without native Acrylic/rounded DWM chrome)
- [.NET 9 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/9.0)

#### Clone, Build & Run

```powershell
git clone https://github.com/Hilo-Inc/ai-cli-usage.git
cd ai-cli-usage
dotnet build -c Release
.\bin\Release\net9.0-windows\CliUsageWidget.exe
```

#### Run the Tests

```powershell
dotnet test tests/CliUsageWidget.Tests
```

#### Publish a Standalone Single-File EXE

To produce a portable self-contained `CliUsageWidget.exe` that does not require the .NET runtime to be installed on the target machine:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The standalone executable will be output to `bin\Release\net9.0-windows\win-x64\publish\CliUsageWidget.exe`.

## macOS

### Install Pre-Built App

1. Download [`CliUsageWidget-1.2.0-macos-universal.zip`](https://github.com/Hilo-Inc/ai-cli-usage/releases/download/v1.2.0/CliUsageWidget-1.2.0-macos-universal.zip) (Apple silicon and Intel).
2. Unzip it and move `CliUsageWidget.app` to `/Applications`.
3. Open it. The app is not notarized, so macOS blocks the first launch: go to **System Settings → Privacy & Security** and click **Open Anyway**.
4. *(Optional)* Click the menu bar icon and enable **Start at Login**.

### Build from Source

#### Prerequisites

- macOS 13 Ventura or later
- Xcode 15+ or the Xcode Command Line Tools (`xcode-select --install`) for the Swift toolchain

#### Clone, Build & Run

```bash
git clone https://github.com/Hilo-Inc/ai-cli-usage.git
cd ai-cli-usage/macos
./build-app.sh
open dist/CliUsageWidget.app
```

`build-app.sh` compiles a release build, generates the app icon, and assembles an ad-hoc signed `dist/CliUsageWidget.app` for your Mac's architecture. Run `UNIVERSAL=1 ./build-app.sh` for a universal (Apple silicon + Intel) app; that requires full Xcode. Move the app to `/Applications` before enabling **Start at Login**, so the login item points at a permanent location.

The widget appears in the top-right corner and adds a three-bar icon to the menu bar. Click the menu bar icon, or right-click the widget, for the full menu. The `✕` button hides the widget; choose **Show / Bring to Front** from the menu bar icon to bring it back.

Choose **Menu Bar** under Layout in the settings panel (or **Menu Bar Panel** in the menu) to replace the icon with live usage gauges. In that layout the floating widget starts hidden: click the gauges to show or hide it, and right-click them for the menu. Opening the app again also brings the widget back.

### macOS Notes

- **Claude Code credentials** live in the login Keychain on macOS. The widget reads them through `/usr/bin/security`, the same tool Claude Code uses, so it does not show its own Keychain prompt. If the token has expired, run `claude` once to refresh it.
- **CLI detection** searches your `PATH` plus the usual install locations (`~/.local/bin`, `/opt/homebrew/bin`, `/usr/local/bin`, `~/.npm-global/bin`, `~/.bun/bin`, `~/.volta/bin`, nvm's Node versions), because apps launched from Finder do not inherit your shell's `PATH`.
- **Pin to Desktop** places the widget just above the desktop icons and behind all app windows, on every Space.
- The app is not notarized. If you download a build rather than compiling it yourself, macOS Gatekeeper will block the first launch; allow it under **System Settings → Privacy & Security → Open Anyway**.

### Development

```bash
cd macos
swift test                                  # unit tests for parsing, formatting, settings and themes
swift run CliUsageWidget                    # run without bundling (Start at Login is unavailable)
swift run CliUsageWidget --snapshot out.png # render the widget to a PNG with sample data
```

`--snapshot` also accepts `--view cards|compact|settings|menubar`, `--theme <id>`, `--used`, and `--live` (query the installed CLIs instead of using sample data). For `--view menubar`, `--density 0|1|2` picks the names, dots or most-urgent-only form and `--light-bar` draws it on a light menu bar. `--rename <cli>=<name>` and `--hide <cli>` preview custom names and hidden CLIs.

The package has two targets: `CliUsageCore` (models, themes, settings, CLI detection, usage providers and the burn-rate and gauge calculations, with no UI dependencies) and `CliUsageWidget` (the AppKit panel, SwiftUI views and menu bar item).

## Configuration

Settings (theme, layout, window position, pin mode, display mode, refresh interval, terminal on Windows, and CLI names and visibility) are saved automatically to:

```text
Windows:  %LOCALAPPDATA%\CliUsageWidget\settings.json
macOS:    ~/Library/Application Support/CliUsageWidget/settings.json
```

## License

[MIT](LICENSE)
