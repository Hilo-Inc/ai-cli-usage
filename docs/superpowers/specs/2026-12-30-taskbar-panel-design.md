# Taskbar panel: design

Status: awaiting approval

## Intent

A third layout beside Cards and Compact. A glance at the taskbar answers two
questions: how much usage is left in the current session, and how fast it is
being used up.

## Goals

- Session usage for every installed CLI, always visible, no hover needed.
- A speed indicator that says whether the session will last until its reset.
- No screen space taken from other windows.

## Non-goals

- Panels on secondary monitors.
- Usage history that survives a restart.
- Changes to how usage is fetched, or to the user's refresh interval.

## Anti-goals

- Covering taskbar buttons, the Widgets button, or the tray.
- Taking keyboard focus, or showing over fullscreen apps.
- Showing a healthy session when the weekly limit is what will block the user.

## Approaches

- **A. Panel over the taskbar's free space (chosen by the user).** Numbers
  always visible and no space used. Costs: the free gap shrinks as apps open,
  and Windows can draw the taskbar over it.
- **B. Thin line on the taskbar's top edge.** Simplest, but the amount is
  approximate and speed has no readable form.
- **C. Bar above the taskbar with reserved space.** Most dependable, but
  permanently costs about 22px of screen height.

Windows 11 has no supported way to embed in the taskbar, so A is a separate
borderless topmost window aligned to it.

## What it shows

    Claude 62% / 80% ››     Codex 91% / 70% ›     agy 18% / 50% ››› 40m
    ▰▰▰▰▰▰▱▱▱▱              ▰▰▰▰▰▰▰▰▰▱            ▰▰▱▱▱▱▱▱▱▱
    ▰▰▰▰▰▰▰▰▱▱              ▰▰▰▰▰▰▰▱▱▱            ▰▰▰▰▰▱▱▱▱▱

- Session / week, with the session bar above the weekly bar (weekly added at the
  user's request; the first version only flagged a low week as `wk 8%`). Arrows
  are about the session. The week is the pool with the least left.

- % left or % used, following the Left/Used toggle (decided with the user after
  trying it; first version always showed % left). Colors and arrows always go
  by what is left.
- For a CLI with several pools (agy), the pool that runs out first before its
  reset, otherwise the one with the least session left (decided with the user).
  Windows with unknown data are ignored, not treated as 0%.
- Bars use the CLI accent, and the existing warning (35%) and danger (15%)
  colors, each by its own percentage.
- No data shows `—`. Cached data is dimmed.
- Hover shows every pool, weekly figures, reset times, and the projection.
- Transparent background. Text follows the Windows taskbar's light or dark
  setting, not the widget theme.

## Speed

Burn rate is percentage points used per hour:

1. From readings in the last 30 minutes, if they span at least 10 minutes.
2. Otherwise the session average: used / time since the session started
   (reset time minus 5 hours), once 10 minutes have passed.
3. Otherwise no indicator.

Compare time until empty (left / rate) with time until reset:

| Result | Shows |
|---|---|
| No usage in the period | nothing |
| Empty later than 1.5x the time to reset | `›` |
| Empty between 1x and 1.5x | `››` |
| Empty before the reset | `›››` and time until empty |

Only fresh readings count: a report whose `UpdatedAt` has not advanced is
skipped. History is per CLI and pool, in memory, and is cleared when usage
drops or the reset time moves to a new session.

## Placement

- Primary monitor's taskbar, vertically centered.
- Centered icons: the gap between the Widgets button (or the screen edge) and
  Start. Left-aligned icons: the gap before the tray.
- As space shrinks, drop in this order: bars narrow, names become colored
  dots, then only the CLI closest to running out. If that does not fit, hide.
- Button positions come from UI Automation, read off the UI thread. If they
  cannot be read, hide rather than risk covering something.
- Reposition and return to the front when the taskbar, display, or DPI
  changes, and on a short timer. Recover when Explorer restarts.
- Hide while a fullscreen app is in front or an auto-hidden taskbar is away.

## Interaction

- Layout setting becomes Cards / Compact / Taskbar, and the tray menu gets a
  matching Taskbar Panel item.
- In Taskbar layout the floating window starts hidden. Left-clicking the panel
  shows or hides it, and it keeps its last Cards or Compact form.
- Right-click opens the existing tray menu.
- Choosing Cards or Compact in settings removes the panel.
- Existing settings files keep working, and the default stays Cards.

## Code

- `Services/BurnRateTracker.cs`: speed calculation, no UI, unit tested.
- `Native/TaskbarLocator.cs`: taskbar bounds, free gap, fullscreen state.
- `TaskbarPanelWindow.xaml(.cs)`: rendering and placement only.
- `MainWindow`: feeds reports to the tracker and panel, and owns the setting.
- UI Automation and Win32 are already available to a WPF app, so the app gains
  no dependency. A small test project is added for the calculation.

## Done when

- Tests cover each speed result, cached readings, resets, and unknown data.
- Checked on the real taskbar: placement, opening apps until the gap shrinks,
  clicking the taskbar, fullscreen, and an Explorer restart.

## Left to the builder

Exact sizes, fonts, timer interval, and animation, if any.
