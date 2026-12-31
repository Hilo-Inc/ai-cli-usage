# Session Resume (Windows) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add a Sessions view that lists saved Claude Code, Codex and Antigravity sessions, newest first, each with a button that resumes it in the user's chosen terminal.

**Architecture:** One lazy reader per CLI yields sessions newest first, and `SessionService` merges them. `TerminalLauncher` turns a session and a terminal choice into a `ProcessStartInfo` without starting it. `SessionsView` draws the list, and `MainWindow` only switches views and supplies the settings.

**Tech Stack:** .NET 9, WPF, `System.Text.Json`, Windows' own `winsqlite3.dll` through P/Invoke, xUnit.

**Spec:** `docs/superpowers/specs/2026-12-31-session-resume-design.md`. macOS gets a separate plan.

## Global Constraints

- No new package, in the app or the tests.
- Never change a CLI's data. Open databases read-only, without `immutable`. Open transcripts with `FileShare.ReadWrite | FileShare.Delete`.
- Never read a whole transcript: some exceed 50 MB.
- Never log session text, send it anywhere or copy it to the widget's files. Fixtures are invented, never copied from real sessions.
- Titles and prompts never reach a command line. Session IDs are `Guid` values. Session folders are passed only as the working directory or as their own argument.
- Start `cmd.exe`, `powershell.exe`, `wt.exe` and the CLI by full path, so that a file in the session's folder can never run instead.
- Nothing is read until Sessions is opened. File and database reads stay off the UI thread.
- Tests must not call anything that reaches `SettingsService.Save`: it writes the user's real settings.
- Build Debug only. The user's own widget runs from `bin\Release` and locks it. Never stop that process.
- Work on branch `feature/session-resume`. Do not push. Leave the untracked `assets/` folder alone: add files by name.
- End commit messages with the `Co-Authored-By` line the session specifies.

Test command, from the repository root: `dotnet test tests/CliUsageWidget.Tests` (50 tests pass today, in about 7 seconds). Add `--filter <ClassName>` for one class.

## Review Focus

1. A Claude session was just compacted: the row shows the user's last real request, not the automatic summary (Task 2).
2. A CLI has the transcript open and is halfway through a line: the session is still listed (Task 2).
3. A CLI update renames a table: that CLI is named as unreadable and the others still list (Tasks 1 and 3).
4. The folder is called something like `R&D; Bob's app`: every terminal opens in it (Task 4).
5. The user changes filter while a slower load is running: the newer choice wins (Task 5).

---

### Task 1: Session model, text rules and merging

**Files:**
- Create: `Services/Sessions/SavedSession.cs`, `Services/Sessions/SessionText.cs`, `Services/Sessions/SessionService.cs`
- Test: `tests/CliUsageWidget.Tests/SessionTextTests.cs`, `tests/CliUsageWidget.Tests/SessionServiceTests.cs`

**Interfaces** (namespace `CliUsageWidget.Services.Sessions`):

```csharp
public sealed record SavedSession(
    string CliId, Guid Id, string Title, string? LastRequest, string? Folder, DateTimeOffset LastActive)
{
    public bool FolderExists { get; init; }   // set by SessionService
    public string? SecondLine { get; }        // LastRequest, or null when it equals Title
}

public interface ISessionReader
{
    string CliId { get; }                     // "claude", "codex" or "agy"
    IEnumerable<SavedSession> Read();         // newest first, lazy; empty when the CLI has no data
}

public sealed record SessionPage(
    IReadOnlyList<SavedSession> Sessions, IReadOnlyList<string> UnreadableClis, bool HasMore);

public sealed class SessionService(IReadOnlyList<ISessionReader> readers)
{
    public SessionPage Load(IReadOnlyCollection<string> cliIds, int count);
}

public static class SessionText
{
    public static string Clean(string? text);
    public static string Title(string? savedTitle, string? openingPrompt);
    public static string? Request(string? text);
    public static string Age(DateTimeOffset then, DateTimeOffset now);
}
```

- [ ] **Step 1: Create the branch and commit the documents**

`git switch -c feature/session-resume`, then add the spec and this plan by name and commit as `docs: design and plan for session resume`.

- [ ] **Step 2: Write the failing text tests**

| Call | Expected |
|---|---|
| `Clean("  a\r\n\t b  ")`, `Clean(null)` | `"a b"`, `""` |
| `Title(" Fix\nlogin ", "x")` | `"Fix login"` |
| `Title("  ", "\n one two three four five six seven")` | `"one two three four five six…"` |
| `Title(null, "one two\nmore")` | `"one two…"` |
| `Title(null, "one two\n")` | `"one two"` |
| `Title(null, " \n ")` | `"Untitled"` |
| `Request(" \n ")` | `null` |
| `Request(new string('a', 600))` | 500 `a` characters followed by `…` |
| `Request(new string('a', 499) + "😀b")` | 499 `a` characters followed by `…`: never half an emoji |
| `Age` for 30 s, 5 min, 2 h, 26 h, 10 days, and 1 min in the future | `just now`, `5m ago`, `2h ago`, `1d ago`, `10d ago`, `just now` |

- [ ] **Step 3: Write the failing service tests**, with a fake reader that takes a list or an exception

| Test | Expected |
|---|---|
| `MergesNewestFirst` | two readers with interleaved times come out in one descending list |
| `HiddenCli_IsNeverRead` | `Load(["claude"], 30)` does not call the codex reader, which throws if read |
| `ReaderThrowsMidway_OthersStillListed` | codex yields one session then throws: only claude's sessions, `UnreadableClis == ["codex"]` |
| `StopsWhenPageIsFull` | a reader that throws on its 32nd item, `count` 30: 30 sessions, `HasMore` true, nothing unreadable |
| `ExactlyOnePage_HasNoMore` | 30 sessions, `count` 30: `HasMore` false |
| `MissingFolder_IsMarked` | `FolderExists` is true for a temp folder, and false for a missing one and for null |

- [ ] **Step 4: Run both classes.** Expected: they do not compile, because the types do not exist.

- [ ] **Step 5: Implement the three files**

`Load` takes `count + 1` sessions from each requested reader inside a `try`, so a failing reader contributes nothing. It then sorts, cuts to `count`, and checks folders for that page only.

- [ ] **Step 6: Run the full test command.** Expected: all pass.

- [ ] **Step 7: Commit** as `feat: add session model and merging`.

---

### Task 2: Claude reader

**Files:**
- Create: `Services/Sessions/ClaudeSessionReader.cs`
- Test: `tests/CliUsageWidget.Tests/ClaudeSessionReaderTests.cs`

**Interfaces:**
- Consumes: `ISessionReader`, `SavedSession`, `SessionText` (Task 1)
- Produces: `public sealed class ClaudeSessionReader(string claudeRoot, int blockSize = 256 * 1024, long maxScan = 16 * 1024 * 1024) : ISessionReader`, where `claudeRoot` is `~/.claude`

- [ ] **Step 1: Write the failing tests**

Each test writes JSONL files to a temp folder, as `projects/<any>/<guid>.jsonl`, and sets their modified times. A normal fixture is:

```json
{"type":"user","entrypoint":"cli","cwd":"C:\\dev\\app","message":{"role":"user","content":"first request"}}
{"type":"user","entrypoint":"cli","message":{"role":"user","content":[{"type":"text","text":"last request"}]}}
{"type":"ai-title","aiTitle":"Saved title"}
```

| Test | Expected |
|---|---|
| `Normal` | title `Saved title`, request `last request`, folder `C:\dev\app`, `LastActive` = modified time |
| `NewestFileFirst` | order follows modified time across project folders |
| `CustomTitle_BeatsLaterAiTitle` | the last `customTitle` wins |
| `Untitled_UsesOpeningPrompt` | title `first request` |
| `SdkOrDesktopRun_IsSkipped` | `entrypoint` `sdk-cli` and `claude-desktop` are not listed |
| `SubagentFile_IsSkipped` | `projects/x/<guid>/subagents/agent-1.jsonl` is not listed |
| `NonUuidName_IsSkipped` | `notes.jsonl` is not listed |
| `Compacted_ShowsRealRequest` | a later `isCompactSummary: true` record is passed over |
| `NonRequests_ArePassedOver` | later records with `isMeta`, `isSidechain`, only a `tool_result` part, text starting `<command-name>`, or text starting `[Request interrupted` |
| `FileOpenAndHalfWritten_IsListed` | the test holds the file open for writing, and it ends in `{"type":"user","mess` |
| `RequestAcrossBlocks_IsWhole` | `blockSize` 16, request `é😀 across blocks` comes back intact |
| `RequestBeyondScanLimit_IsOmitted` | small `maxScan`: session listed, `LastRequest` null |
| `NoPromptAnywhere_IsSkipped` | not listed |
| `NoCwd_HasNullFolder` | listed, `Folder` null |
| `NoClaudeFolder_IsEmpty` | a missing root gives an empty list and no exception |

- [ ] **Step 2: Run `--filter ClaudeSessionReaderTests`.** Expected: does not compile.

- [ ] **Step 3: Implement the reader**

- Sort all `projects/*/*.jsonl` by modified time, then open files one at a time as the caller asks for them.
- Head, 64 KB: first `entrypoint`, first `cwd`, first prompt. Tail, 64 KB: titles.
- Backward scan: keep the unfinished front of each block as bytes and join it to the next block before decoding, so characters are never split. Parse a line only if its bytes contain `"user"`.
- If there is no opening prompt in the head, use the last request to make the title.
- A file that vanishes or cannot be opened is skipped. It does not fail the whole CLI.

- [ ] **Step 4: Run the full test command.** Expected: all pass.

- [ ] **Step 5: Commit** as `feat: read saved Claude sessions`.

---

### Task 3: Codex and Antigravity readers

**Files:**
- Create: `Native/WinSqlite.cs`, `Services/Sessions/CodexSessionReader.cs`, `Services/Sessions/AgySessionReader.cs`
- Test: `tests/CliUsageWidget.Tests/TestDatabase.cs`, `CodexSessionReaderTests.cs`, `AgySessionReaderTests.cs` (same folder)

**Interfaces:**
- Consumes: `ISessionReader`, `SavedSession`, `SessionText` (Task 1)
- Produces:

```csharp
// namespace CliUsageWidget.Native; throws IOException with SQLite's message on any error
public sealed class WinSqlite : IDisposable
{
    public static WinSqlite OpenReadOnly(string path);
    public IEnumerable<string?[]> Query(string sql, params string[] parameters);  // every value as text
    public bool HasColumn(string table, string column);
}
public sealed class CodexSessionReader(string codexRoot) : ISessionReader;   // ~/.codex
public sealed class AgySessionReader(string geminiRoot) : ISessionReader;    // ~/.gemini
```

- [ ] **Step 1: Write `TestDatabase.Create(string path, string sql)`**

It P/Invokes `winsqlite3.dll` (`sqlite3_open_v2` with flags 6, `sqlite3_exec`, `sqlite3_close`) to build fixtures. It belongs to the test project only, so the app has no way to write a database.

- [ ] **Step 2: Write the failing Codex tests**

Fixture columns for `threads`: `id, updated_at, source, cwd, title, archived, thread_source, first_user_message, name`. For `thread_items`: `thread_id, rollout_ordinal, item_type, item_json`.

| Test | Expected |
|---|---|
| `Normal` | cwd `\\?\C:\dev\app` gives `C:\dev\app`; `updated_at` is Unix seconds; the request comes from the highest `rollout_ordinal` |
| `UncFolder` | `\\?\UNC\server\share` gives `\\server\share` |
| `TitleOrder` | the last matching `thread_name` in `session_index.jsonl`, then `name`, then `first_user_message`; never `title` |
| `AutomatedAndArchived_AreSkipped` | `source='exec'`, `archived=1` and `thread_source='subagent'` are skipped; null and `user` are kept |
| `HighestNumberedDatabase_IsUsed` | `state_10.sqlite` beats `state_9.sqlite` |
| `ImageParts_AreIgnored` | content of `localImage` then `text` gives the text |
| `NoHistoryDatabase_StillLists` | `LastRequest` null |
| `HalfWrittenIndexLine_IsIgnored` | the other names still apply |
| `OlderDatabaseWithoutNameColumns_StillLists` | no `name` or `thread_source` column |
| `ThreadsTableMissing_Throws` | `Read()` throws, so the service reports Codex as unreadable |
| `NoCodexFolder_IsEmpty` | empty |

- [ ] **Step 3: Write the failing Antigravity tests**

Fixture columns: `conversation_id, title, preview, last_modified_time, workspace_uris, parent_conversation_id, app_data_dir, non_top_level`.

| Test | Expected |
|---|---|
| `Normal` | `file:///C:/dev/a%20b` gives `C:\dev\a b`; the time `2026-12-30 00:28:16.2446776+00:00` is parsed exactly; request = `preview` |
| `EncodedDriveColon` | `file:///c%3A/dev/x` gives `c:\dev\x` (`Uri.LocalPath` alone gives `/c:/dev/x`) |
| `Untitled_UsesPreview` | first six words of `preview` |
| `AppAndChildConversations_AreSkipped` | another `app_data_dir`, or `non_top_level=1` |
| `OlderDatabase_UsesParentId` | no `non_top_level` column: rows with a parent are skipped |
| `ChromeExtensionSession_IsSkipped` | skipped when any workspace, not just the first, is in `<geminiRoot>/chrome-bridge/` |
| `SimilarFolderName_IsKept` | a workspace in `<geminiRoot>/chrome-bridge-notes` is kept |
| `MixedOffsets_SortByInstant` | `+00:00` and `-05:00` rows are ordered by actual time |
| `NoWorkspace_HasNullFolder` | `[]` gives `Folder` null |
| `NoDatabase_IsEmpty` | empty |

- [ ] **Step 4: Run both classes.** Expected: they do not compile.

- [ ] **Step 5: Implement `WinSqlite`**

`StdCall`, open flag `SQLITE_OPEN_READONLY` (1), UTF-8 in both directions, bound parameters, `sqlite3_busy_timeout` of 1000 ms. Finalize statements even when the caller stops reading early.

- [ ] **Step 6: Implement both readers**

Use the queries and rules in the spec's Codex and Antigravity sections. Codex looks up each last request only when that session is asked for, and any failure there gives null. Antigravity reads its rows and sorts in memory, because text order is wrong across offsets. Skip rows whose ID is not a UUID.

- [ ] **Step 7: Run the full test command.** Expected: all pass.

- [ ] **Step 8: Commit** as `feat: read saved Codex and Antigravity sessions`.

---

### Task 4: Terminal launcher and setting

**Files:**
- Create: `Services/TerminalLauncher.cs`
- Modify: `Services/SettingsService.cs` (`WidgetSettings`)
- Test: `tests/CliUsageWidget.Tests/TerminalLauncherTests.cs`, `WidgetSettingsTests.cs` (same folder)

**Interfaces:**
- Consumes: `SavedSession` (Task 1), `CliDetector`
- Produces:

```csharp
public enum TerminalChoice { Default, WindowsTerminal, PowerShell, CommandPrompt }

public sealed record TerminalPaths(string Cmd, string PowerShell, string? WindowsTerminal)
{
    public static TerminalPaths Find();   // PowerShell is pwsh when found
}

public static class TerminalLauncher
{
    public static string? FindCli(string cliId);
    public static IReadOnlyList<TerminalChoice> Available(TerminalPaths paths);
    public static TerminalChoice Resolve(string? saved, TerminalPaths paths);
    public static ProcessStartInfo Build(SavedSession session, string cliPath, TerminalChoice terminal, TerminalPaths paths);
}
// WidgetSettings gains: public string? Terminal { get; set; }   null means Default
```

- [ ] **Step 1: Write the failing command tests**

`<args>` is `--resume <id>` for claude, `resume <id>` for codex and `--conversation <id>` for agy. Assert the exact `FileName`, and `ArgumentList` or `Arguments`, for all three CLIs. In every case `WorkingDirectory` is the session folder and `UseShellExecute` is false.

| Terminal | `.exe` CLI | `.cmd` or `.bat` CLI |
|---|---|---|
| Default | `FileName` = CLI; list: args | cmd; `Arguments` = `/s /c ""<cli>" <args>"` |
| Windows Terminal | wt; list: `-d`, folder, CLI, args | wt; list: `-d`, folder, cmd, `/c`, CLI, args |
| PowerShell | list: `-NoExit`, `-Command`, `& '<cli>' <args>` | the same |
| Command Prompt | cmd; `Arguments` = `/s /k ""<cli>" <args>"` | the same |

`cmd` needs the raw `Arguments` string, because `ArgumentList` escapes quotes in a way `cmd` does not read. The cmd and PowerShell forms were run against a fake `.cmd` CLI in a folder named `launch a & b;c's`, and passed the right arguments.

More tests:
- `AwkwardFolder`: for the folder `C:\R&D; Bob's app`, Windows Terminal gets `C:\R&D\; Bob's app`, and for the other terminals the folder appears only in `WorkingDirectory`.
- `SemicolonInCliPath`: escaped as `\;` for Windows Terminal.
- `QuoteInCliPath`: `C:\Bob's\claude.exe` becomes `& 'C:\Bob''s\claude.exe' …` for PowerShell.
- `DefaultTerminal_RunsCmdShim`: in a temp folder named `a & b;c's`, create a fake CLI, `fake cli.cmd`, containing `@echo %*> out.txt`. Build with Default, set `CreateNoWindow`, start it and wait up to 10 seconds. `out.txt` is in that folder and contains `--resume <id>`.

- [ ] **Step 2: Write the failing setting tests**

- `Resolve` gives `Default` for null, `""`, `"iTerm"` and `"7"`, and for `"WindowsTerminal"` when `paths.WindowsTerminal` is null. It gives `PowerShell` for `"PowerShell"`.
- `Available` leaves out Windows Terminal when it is not found.
- In `WidgetSettingsTests`: an old file without `Terminal` loads with null, and `"Terminal": "iTerm"` loads with the other settings intact.

- [ ] **Step 3: Run both classes.** Expected: they do not compile.

- [ ] **Step 4: Implement**

Match saved names against the four enum names rather than using `Enum.TryParse`, which accepts numbers. Take cmd and Windows PowerShell from `Environment.SystemDirectory`. Find `pwsh` and `wt` with `CliDetector.FindExecutable`, with `%LOCALAPPDATA%\Microsoft\WindowsApps\wt.exe` as the fallback path for `wt`.

- [ ] **Step 5: Run the full test command.** Expected: all pass.

- [ ] **Step 6: Commit** as `feat: build resume commands for each terminal`.

---

### Task 5: Sessions view

**Files:**
- Create: `SessionsView.xaml`, `SessionsView.xaml.cs`, `tests/CliUsageWidget.Tests/UiThread.cs`
- Modify: `tests/CliUsageWidget.Tests/MainWindowTests.cs` (use `UiThread`)
- Test: `tests/CliUsageWidget.Tests/SessionsViewTests.cs`

**Interfaces:**
- Consumes: `SessionService`, `SavedSession`, `SessionPage`, `SessionText.Age` (Task 1), `WidgetTheme`
- Produces:

```csharp
public sealed record SessionCli(string Id, string Name, string AccentHex, string? ExePath);

public partial class SessionsView : System.Windows.Controls.UserControl
{
    public SessionsView(SessionService service, Action<SavedSession> resume);  // resume throws if the launch fails
    public void Configure(IReadOnlyList<SessionCli> clis, WidgetTheme theme);  // redraws, does not read
    public Task ReloadAsync();
    public string StatusText { get; }
    public event Action? StatusChanged;
}
```

- [ ] **Step 1: Move the UI-thread test code into `UiThread`**

WPF allows one `Application` per process, so every UI test must share it. `UiThread.Run(Action)` and `UiThread.RunAsync(Func<Task>)` run on a single STA thread with a running dispatcher. That thread creates the `Application` and the stand-in button styles now in `MainWindowTests`. Run the full test command: 50 original tests plus those from Tasks 1–4 still pass.

- [ ] **Step 2: Write the failing view tests**

Name these elements in the XAML so that tests can use `FindName`: `FilterHost`, `RowsHost`, `MessageText`, `WarningText`, `ShowMoreBtn`. Use fake readers.

| Test | Expected |
|---|---|
| `ListsRows` | one `RowsHost` child per session; title, second line, folder name and age are present |
| `None` | `MessageText` = `No saved sessions found.` |
| `FirstLoad_ShowsReading` | `MessageText` = `Finding sessions…` until the reader is released |
| `Reload_KeepsRows` | old rows stay while a second load is held |
| `UnreadableCli_IsNamed` | `WarningText` contains the `SessionCli.Name`, not the ID |
| `OneCli_HasNoFilters`, `TwoClis_HaveAllPlusEach` | 0 and 3 pills |
| `Filter_ReadsOnlyThatCli` | and returns to 30 rows after "Show more" |
| `NewerFilterWins` | the load for All is held, Codex is clicked, then All is released: only Codex rows |
| `HiddenFilterCli_FallsBackToAll` | `Configure` without the selected CLI |
| `ShowMore` | 45 sessions: 30 rows, then 45 and the button is gone |
| `Status` | `30 most recent` when there are more, otherwise `12 sessions` or `1 session` |
| `ResumeDisabled` | with `FolderExists` false, `Folder` null, or `ExePath` null; each has its own tooltip |
| `Resume_CallsBackOnce` | the button is disabled straight after the click |
| `LaunchFails` | the callback throws: that row's second line starts `Couldn't open the terminal` |

- [ ] **Step 3: Run `--filter SessionsViewTests`.** Expected: does not compile.

- [ ] **Step 4: Implement the view**

- Layout as in the spec's sketch. The rows are in a `ScrollViewer` with `MaxHeight` = the smaller of 420 and the work area height minus 200.
- Use the theme's card, text and pill colors, and the `SettingsOptionButton` style for pills, Resume and "Show more", as `MainWindow.BuildOptionPill` does. The danger color is `DangerTextHex`.
- Titles, requests and folder names trim to one line with an ellipsis.
- Set `ToolTipService.ShowOnDisabled` on Resume, or the reason never appears. Give Resume an automation name that includes the title.
- Run `Load` with `Task.Run`, and number each load so that only the latest one draws.
- Resume is enabled again after two seconds.

- [ ] **Step 5: Run the full test command.** Expected: all pass.

- [ ] **Step 6: Commit** as `feat: add the sessions view`.

---

### Task 6: Connect the view to the widget

**Files:**
- Modify: `MainWindow.xaml` (header title, view host), `MainWindow.xaml.cs`, `App.xaml` (tab style), `Services/UsageProviders.cs` (accent colors), `README.md`
- Test: `tests/CliUsageWidget.Tests/MainWindowTests.cs`, `UiThread.cs` (add the new style key)

**Interfaces:**
- Consumes: `SessionsView`, `SessionCli` (Task 5); `TerminalLauncher`, `TerminalPaths` (Task 4); all three readers (Tasks 2 and 3)
- Produces: `public MainWindow(SessionService? sessions = null)`, where null means the real readers; `public void ShowUsage()`; `public void ShowSessions()`

- [ ] **Step 1: Write the failing window tests**, passing a service with no readers

- `StartsOnUsage`: `SessionsHost` is collapsed.
- `ShowSessions_HidesUsage`: `SessionsHost` is visible; `CardsHost`, `CompactStrip` and `ModeToggleBtn` are collapsed.
- `ShowUsage_RestoresLayout`: every visibility is as it was at the start.

- [ ] **Step 2: Run `--filter MainWindowTests`.** Expected: does not compile.

- [ ] **Step 3: Switch views**

- Replace `HeaderTitleText` with two buttons, `UsageTab` and `SessionsTab`, in a new flat `HeaderTabButton` style. The active tab uses `TitleForegroundHex`, the other `MutedTextHex`. Both must fit beside the buttons at the 344px width.
- Add a `SessionsHost` border after `CardsHost`, and put visibility for both views in `ApplyUiStateFromSettings`.
- Clicking a tab while Settings is open closes Settings and shows that view. Done returns to the view that was open.
- On Sessions, `CollapseBtn` always shows the collapse icon, and a click sets `IsCollapsed = true` and switches to Usage.
- Pass `Configure` the installed, visible CLIs from `_providers`, not `_latestReports`, which is empty until the first refresh ends. Names are the user's label, or `CliUsageReport.ShortName`. Accents are repeated literals in each provider today, so add `string AccentHex { get; }` to `ICliUsageProvider` (`#E08256` claude, `#10B981` codex, `#5B9BFF` agy), and use it for that provider's reports too.

- [ ] **Step 4: Decide when it loads and what the footer says**

- Reload in `ShowSessions`, on `⟳`, on `IsVisibleChanged` to visible, and when Settings closes, only while Sessions is the open view.
- `⟳` on Sessions does not call `RefreshAllAsync`.
- `UpdateFooterText` shows `StatusText` on Sessions. `RefreshAllAsync` runs on a timer, so it must not overwrite that footer or disable `⟳` while Sessions is open.
- `ApplyTheme` and `ApplyCliPreferences` call `Configure` again.

- [ ] **Step 5: Add the tray item and the terminal setting**

- "Sessions…" goes after "Refresh Now". It calls `RevealFromTray`, then `ShowSessions`.
- Add a "Terminal" row after "Refresh", with a pill for each `Available` choice: `Default`, `Windows Terminal`, `PowerShell`, `Command Prompt`. A click saves the enum name.
- Four pills do not fit on one line, so change `BuildPrefRow` to a right-aligned `WrapPanel`. Move 4px of the row's bottom margin onto the pills, so that other rows keep their height.
- The resume callback finds the CLI, builds the command and calls `Process.Start`.

- [ ] **Step 6: Run the full test command.** Expected: all pass.

- [ ] **Step 7: Update the README**

- Features: the Sessions view, marked `(Windows)`, with the terminal choice.
- What is read from disk, read-only and never sent anywhere: `~/.claude/projects`, `~/.codex/state_*.sqlite`, `~/.codex/thread_history_*.sqlite`, `~/.codex/session_index.jsonl` and `~/.gemini/antigravity-cli/conversation_summaries.db`.
- Add Sessions to the tray menu list and the terminal to the list of saved settings.

- [ ] **Step 8: Commit** as `feat: list and resume sessions from the widget`.

---

### Task 7: Check it on the real PC

**Files:** none, unless a check finds a bug. Fix a bug with a failing test first.

- [ ] **Step 1: Time the first page on real data**

Use a throwaway console project in the session's scratchpad folder that references the app. It loads 30 sessions three times and prints only counts and milliseconds, never session text. Expected: the first load is under 1,000 ms, with no unreadable CLI.

- [ ] **Step 2: Swap widgets, with the user's help**

Only one copy can run. Ask the user to choose Exit in their widget's tray menu. Copy `%LOCALAPPDATA%\CliUsageWidget\settings.json` to the scratchpad, then start `bin\Debug\net9.0-windows\CliUsageWidget.exe` from Explorer, not from a Claude terminal whose environment it would inherit.

- [ ] **Step 3: Check the view**

One light and one dark theme; Cards, Compact and Taskbar layouts; filters; "Show more"; Settings and Done; compact button from Sessions; tray "Sessions…" while the widget is hidden. Leave Sessions open through one automatic usage refresh, with the interval at 1 minute: the footer and `⟳` do not change.

- [ ] **Step 4: Resume sessions, with the user's agreement**

Let the user pick which sessions to resume, because this opens their real conversations. Resume one per CLI and use each of the four terminals at least once. Expected: the right conversation, in the right folder. Send no prompt.

- [ ] **Step 5: Restore and report**

Exit the Debug copy from its tray menu, restore `settings.json`, and ask the user to start their own widget again. Run the full test command once more, then report any check that was skipped. Version number, merge and release wait for the user.
