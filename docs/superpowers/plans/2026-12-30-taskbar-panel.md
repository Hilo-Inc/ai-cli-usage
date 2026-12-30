# Taskbar Panel Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a Taskbar layout that shows each CLI's session % left and burn speed in the taskbar's free space.

**Architecture:** Two pure classes turn usage reports into gauges (speed, pool choice, warnings). A locator finds the free gap on the primary taskbar through Win32 and UI Automation. A separate transparent, non-activating topmost WPF window draws the gauges there, and `MainWindow` feeds it and owns the setting.

**Tech Stack:** .NET 9, WPF, WinForms tray icon, UI Automation (`System.Windows.Automation`), xUnit for tests.

**Spec:** `docs/superpowers/specs/2026-12-30-taskbar-panel-design.md`

## Global Constraints

- The app gains no package dependency. xUnit packages go in the test project only.
- The panel always shows % left, whatever `ShowUsedInsteadOfRemaining` says.
- Thresholds: warning at 35% left, danger at 15% left, weekly flag at 15% left or less.
- Primary monitor only. Never cover a taskbar button, Widgets, or the tray: if unsure, hide.
- The panel never takes focus.
- Existing `settings.json` files load unchanged, and the default layout stays Cards.
- `TaskbarLocator` and window placement use physical pixels. WPF layout uses DIPs.
- Work on branch `feature/taskbar-panel`, never directly on `main`. Do not push.
- Build once, then run tests with `--no-build`. Never run two builds of this project at once: they share `obj/`.

## Review Focus

1. The reset time passes between refreshes: no arrows and never a negative time (Task 1).
2. The reset time wobbles by a few seconds between readings: history is kept (Task 1).
3. A plan reports no 5-hour window: the gauge shows `—`, not a red 0% (Task 2).
4. The panel is turned off while the floating window is hidden: the floating window appears, so the app never vanishes (Task 5).
5. Exit is chosen when the floating window was never shown: the process ends and the tray icon goes (Task 5).

---

### Task 1: Burn rate

**Files:**
- Create: `Services/BurnRateTracker.cs`
- Create: `tests/CliUsageWidget.Tests/CliUsageWidget.Tests.csproj`
- Create: `tests/CliUsageWidget.Tests/BurnRateTrackerTests.cs`
- Modify: `CliUsageWidget.csproj` (exclude `tests/**` from default items)

**Interfaces:**
- Consumes: `CliUsageReport`, `QuotaGroup`, `QuotaWindow` from `Models/UsageModels.cs`
- Produces:
  - `enum BurnLevel { None, Calm, Close, WillRunOut }`
  - `readonly record struct BurnReading(BurnLevel Level, TimeSpan? TimeToEmpty)`
  - `sealed class BurnRateTracker` with `void Record(CliUsageReport report)` and `BurnReading Evaluate(string cliId, QuotaGroup group, DateTimeOffset now)`

- [ ] **Step 1: Create the branch and the test project**

`git switch -c feature/taskbar-panel`. The test project targets `net9.0-windows` with `UseWPF` true, references `../../CliUsageWidget.csproj`, and uses `Microsoft.NET.Test.Sdk`, `xunit` and `xunit.runner.visualstudio`. Add `<DefaultItemExcludes>$(DefaultItemExcludes);tests/**</DefaultItemExcludes>` to the app project.

- [ ] **Step 2: Write the failing tests**

Helper `Report(DateTimeOffset at, double used, DateTimeOffset? reset)` builds a successful `claude` report with one group and `UpdatedAt = at`. Build windows with an object initializer, not `FromUsed`, which compares against the real clock. `T` is a fixed time.

| Test | Readings (time, used) | Reset | Evaluate at | Expected |
|---|---|---|---|---|
| `RecentReadings_Calm` | T 10, T+20m 12 | T+3h | T+20m | `Calm` |
| `RecentReadings_Close` | T 40, T+20m 46 | T+2h50m | T+20m | `Close` (3h to empty, 2.5h to reset) |
| `RecentReadings_WillRunOut` | T 40, T+20m 60 | T+3h | T+20m | `WillRunOut`, 40 minutes |
| `Idle_ShowsNothing` | T 40, T+20m 40 | T+3h | T+20m | `None` |
| `OneReading_UsesSessionAverage` | T 50 | T+4h | T | `WillRunOut`, 1 hour |
| `SessionUnderTenMinutes_None` | T 5 | T+4h55m | T | `None` |
| `CachedReading_Ignored` | T 40, T+20m 60, then the T+20m report again | T+3h | T+30m | `WillRunOut`, 40 minutes |
| `UsageDrop_ClearsHistory` | T 90, T+20m 2 | T+20m, then T+5h20m | T+20m | `None` |
| `ResetJitter_KeepsHistory` | T 40, T+20m 60 | T+3h, then T+3h+5s | T+20m | `WillRunOut`, 40 minutes |
| `ResetPassed_None` | T 40, T+20m 60 | T+25m | T+30m | `None` |
| `NoReset_None` | T 0 | null | T | `None` |
| `Empty_None` | T 90, T+20m 100 | T+3h | T+20m | `None` |
| `UnknownWindow_None` | one report with `IsKnown = false` | T+3h | T | `None` |

Add `PoolsAreTrackedSeparately`: one report with groups `Gemini` (10 to 10) and `Claude & GPT` (40 to 60) gives `None` and `WillRunOut`.

- [ ] **Step 3: Run the tests and see them fail**

Run: `dotnet test tests/CliUsageWidget.Tests`
Expected: compile error, `BurnRateTracker` not found.

- [ ] **Step 4: Implement `BurnRateTracker`**

- History key: `(CliId, GroupName ?? "")`. Samples are `(UpdatedAt, UsedPercent, ResetsAt)`.
- `Record` skips failed reports, unknown windows, and any `UpdatedAt` not newer than the last sample. It clears the key first when used drops or the reset time moves by more than 10 minutes.
- `Evaluate` returns `None` if the window is unknown, 0% is left, or the reset is null or not after `now`.
- Rate: oldest to newest sample within 30 minutes of `now`, if they span at least 10 minutes. Otherwise `used / (now - (reset - 5h))` if at least 10 minutes have elapsed. Otherwise `None`. A rate of 0 or less is `None`.
- `ratio = timeToEmpty / timeToReset`: below 1 is `WillRunOut`, up to and including 1.5 is `Close`, above is `Calm`.

- [ ] **Step 5: Run the tests and see them pass**

Run: `dotnet test tests/CliUsageWidget.Tests`
Expected: 14 passed.

- [ ] **Step 6: Commit** `feat: add session burn rate tracker`, including the spec and this plan.

---

### Task 2: Gauge content

**Files:**
- Create: `Services/PanelGauge.cs`
- Create: `tests/CliUsageWidget.Tests/PanelGaugeTests.cs`

**Interfaces:**
- Consumes: Task 1's `BurnRateTracker` and `BurnReading`
- Produces:
  - `sealed record PanelGauge(string CliId, string ShortName, string AccentHex, double? SessionLeft, BurnReading Burn, double? WeeklyWarning, bool IsStale, string Tooltip)`
  - `static PanelGauge PanelGauge.From(CliUsageReport report, BurnRateTracker tracker, DateTimeOffset refreshStartedAt, DateTimeOffset now)`
  - `static PanelGauge? PanelGauge.MostUrgent(IReadOnlyList<PanelGauge> gauges)`
  - `string PanelGauge.SpeedText`: `""`, `"›"`, `"››"`, or `"››› 40m"`

- [ ] **Step 1: Write the failing tests**

- `PicksPoolWithLeastSessionLeft`: pools 80 and 18 left give `SessionLeft == 18`.
- `IgnoresUnknownPools`: an unknown pool and one at 80 give 80.
- `NoKnownSession_IsNull`: only unknown pools give `SessionLeft == null`.
- `FailedReport_IsNullWithError`: `SessionLeft == null`, and the tooltip contains the error message.
- `WeeklyWarning_AtFifteen`: weekly 15 left gives 15, weekly 16 gives null, unknown weekly gives null. With several pools, use the lowest known weekly.
- `Stale_WhenOlderThanRefresh`: `UpdatedAt` before `refreshStartedAt` is stale, and after it is not.
- `SpeedText_Formats`: `None` is `""`, `Calm` is `›`, `Close` is `››`, `WillRunOut` is `››› 40m` at 40 minutes and `››› 1h 5m` at 65.
- `Tooltip_ListsEveryPool`: contains both pool names, session and weekly percentages, `FormatResetLocalTime()`, and, for `WillRunOut`, `Runs out in about 40m at this pace`.
- `MostUrgent_PrefersRunningOutSoonest`: `WillRunOut` in 30m beats a gauge with 5% left and no burn. Without any `WillRunOut`, the lowest of session left and weekly warning wins. An empty list gives null.

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/CliUsageWidget.Tests`
Expected: compile error, `PanelGauge` not found.

- [ ] **Step 3: Implement `PanelGauge`**

Short names match `BuildCompactChip`: `Claude`, `Codex`, `agy`, otherwise `DisplayName`.

- [ ] **Step 4: Run them and see them pass.** Same command, expected: all passed.

- [ ] **Step 5: Commit** `feat: add taskbar gauge content`.

---

### Task 3: Finding the free gap

**Files:**
- Create: `Native/TaskbarLocator.cs`
- Create: `tests/CliUsageWidget.Tests/TaskbarGapTests.cs`

**Interfaces:**
- Produces (rectangles are `System.Drawing.Rectangle`, physical pixels):
  - `sealed record TaskbarSnapshot(Rectangle Taskbar, bool IsCentered, Rectangle? Widgets, Rectangle? Start, int TrayLeft, IReadOnlyList<Rectangle> Buttons)`
  - `static Rectangle? TaskbarLocator.ComputeGap(TaskbarSnapshot snapshot)`
  - `static TaskbarSnapshot? TaskbarLocator.Read()`: blocking, called off the UI thread, null when anything needed is missing
  - `static bool TaskbarLocator.ShouldHide()`: fullscreen app in front, or auto-hidden taskbar away
  - `static bool TaskbarLocator.IsSupported`: Windows build 22000 or later

- [ ] **Step 1: Write the failing tests**

Taskbar is `(0, 1380, 2560, 60)`, tray left is 2198. The first two cases use values measured on the real taskbar.

- `Centered_BetweenWidgetsAndStart`: Widgets 8 to 198, Start at 617 gives left 198, right 617.
- `Centered_NoWidgets_StartsAtEdge`: gives left 0, right 617.
- `Centered_NoStart_IsNull`.
- `LeftAligned_BetweenLastButtonAndTray`: last app button ends at 900 gives left 900, right 2198.
- `LeftAligned_WidgetsBesideTray`: Widgets 2000 to 2190 gives left 900, right 2000.
- `NoRoom_IsNull`: last button ends at 2198.

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/CliUsageWidget.Tests`
Expected: compile error, `TaskbarLocator` not found.

- [ ] **Step 3: Implement `TaskbarLocator`**

- Taskbar: `FindWindow("Shell_TrayWnd")` and `GetWindowRect`. Tray left: its `TrayNotifyWnd` child.
- Buttons: one `FindAll(Descendants, ControlType.Button)` under the taskbar element, about 30 ms. `WidgetsButton` and `StartButton` are matched by `AutomationId`. `Buttons` holds only those left of the tray.
- `IsCentered`: `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarAl`, where a missing value means centered.
- `Read` catches UI Automation and COM exceptions and returns null.
- Fullscreen: the foreground window covers the primary monitor's bounds, has no `WS_CAPTION`, and is not `Progman`, `WorkerW`, or the taskbar. Auto-hidden: no more than 4px of the taskbar is on the monitor.

- [ ] **Step 4: Run them and see them pass.** Same command, expected: all passed.

- [ ] **Step 5: Commit** `feat: locate free taskbar space`.

---

### Task 4: The panel window

**Files:**
- Create: `TaskbarPanelWindow.xaml`, `TaskbarPanelWindow.xaml.cs`
- Modify: `Native/WindowInterop.cs`

**Interfaces:**
- Consumes: `PanelGauge`, `TaskbarLocator`, `WidgetTheme`
- Produces:
  - `TaskbarPanelWindow` with `void Update(IReadOnlyList<PanelGauge> gauges, WidgetTheme theme)`, `event Action? ToggleRequested`, `event Action? MenuRequested`
  - `WindowInterop.ApplyPanelStyle(IntPtr hwnd)`: `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`
  - `WindowInterop.PlaceTopmost(IntPtr hwnd, Rectangle bounds)`: `SetWindowPos` with `HWND_TOPMOST` and `SWP_NOACTIVATE`

- [ ] **Step 1: Build the window**

- `AllowsTransparency`, `WindowStyle=None`, `ShowActivated=False`, `ShowInTaskbar=False`. The root background is `#01000000`, so the whole panel is clickable.
- Each gauge has two rows. Top: name, `62%`, `SpeedText`, then `wk 8%` when `WeeklyWarning` is set. Bottom: the bar.
- Bar and percentage colors reuse the theme's accent, warning and danger values at 35% and 15%. `›››` uses danger, `››` warning, and `›` muted text.
- Neutral text is near-white or near-black by `SystemUsesLightTheme`, re-read on each placement pass.
- Null `SessionLeft` shows `—`. Stale gauges use 55% opacity. An empty list shows a single `—`.

- [ ] **Step 2: Fit to the gap**

Build the content at each density in order, measure it, and use the first that fits the gap minus 8 DIPs each side: full (72 DIP bars), narrow (44 DIP bars), dots instead of names, then `MostUrgent` only. If none fits, hide.

- [ ] **Step 3: Keep it in place**

- Every 2 seconds, run `TaskbarLocator.Read()` on a background thread, never two at once. Hide if it returns null or there is no gap.
- Every second, and on `EVENT_SYSTEM_FOREGROUND` through `SetWinEventHook`, check `ShouldHide()` and call `PlaceTopmost`.
- Look the taskbar up afresh on each pass, so an Explorer restart needs no special handling.
- Unhook and stop the timers in `OnClosed`.

- [ ] **Step 4: Build and run the existing tests**

Run: `dotnet build tests/CliUsageWidget.Tests`, then `dotnet test tests/CliUsageWidget.Tests --no-build`
Expected: 0 warnings, all passed. The window is checked on screen in Task 5, once something opens it.

- [ ] **Step 5: Commit** `feat: add taskbar panel window`.

---

### Task 5: Wire it into the app

**Files:**
- Modify: `Services/SettingsService.cs`, `MainWindow.xaml.cs`, `App.xaml.cs`, `README.md`
- Create: `tests/CliUsageWidget.Tests/WidgetSettingsTests.cs`

**Interfaces:**
- Consumes: everything above
- Produces: `bool WidgetSettings.ShowTaskbarPanel` (default false), `void MainWindow.Start()`

- [ ] **Step 1: Write the failing test**

`OldSettingsFile_KeepsLayout`: JSON with `IsCollapsed: true` and no `ShowTaskbarPanel` deserializes to `IsCollapsed == true` and `ShowTaskbarPanel == false`.

- [ ] **Step 2: Run it and see it fail**, then add the property and see it pass.

Run: `dotnet test tests/CliUsageWidget.Tests`

- [ ] **Step 3: Start without flashing the floating window**

Move the body of `MainWindow_Loaded` into `Start()`. `App.OnStartup` calls `EnsureHandle()` through `WindowInteropHelper`, then `Start()`, then `Show()` only when the panel is not in use.

- [ ] **Step 4: Feed and control the panel**

- `RefreshAllAsync` notes its start time and calls `Record` for each report. `RenderReports` also updates the panel, so the 30-second timer and theme changes reach it.
- `SetTaskbarPanel(bool on)` saves the setting, opens or closes the panel, syncs the menu, and re-renders settings. Turning it off reveals the floating window if hidden.
- Settings row `Layout`: Cards / Compact / Taskbar. Choosing Cards or Compact calls `SetTaskbarPanel(false)`. Taskbar leaves the floating window open until the user hides it.
- Tray menu: `Taskbar Panel`, checkable, after `Compact Strip View`.
- Offer both only when `TaskbarLocator.IsSupported`, and treat the setting as off otherwise.
- `ToggleRequested` hides the floating window if visible, otherwise calls `RevealFromTray()`. `MenuRequested` opens the tray menu at the cursor.
- Close the panel in `MainWindow_Closing` when exiting.

- [ ] **Step 5: Build, test, and check on the real taskbar**

Back up `%LOCALAPPDATA%\CliUsageWidget\settings.json` first and restore it at the end. Check with screenshots:

- The panel sits between Widgets and Start, with percentages matching the cards.
- Opening apps narrows it through each density, and it never overlaps a button.
- Clicking the taskbar and opening Start leave it visible afterwards.
- It hides for a fullscreen window and returns.
- Left click shows and hides the floating window, right click opens the menu, and neither takes focus from the active app.
- Turning the panel off while the floating window is hidden reveals that window.
- Exit works when the floating window was never shown: no process left and no tray icon.
- Explorer restart: ask the user before doing this, since it closes their open folder windows.

- [ ] **Step 6: Update `README.md`**

Add the taskbar panel to Features, with what the arrows mean and that it needs Windows 11, and add `dotnet test tests/CliUsageWidget.Tests` under Build from Source.

- [ ] **Step 7: Commit** `feat: add taskbar layout`.
