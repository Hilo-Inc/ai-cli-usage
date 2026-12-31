# Session resume: design

Status: approved 2026-12-31

## Intent

A second view in the widget that lists saved Claude Code, Codex and Antigravity
sessions, most recent first. Each row says what the session was about and has a
button that reopens it in the terminal chosen in settings.

The user asked for the feature, the separate view, the recency order, the
short title and the terminal setting. They have not said what prompted it; the
working assumption is that finding and reopening an old session takes too long.

## Goals

- One list across all three CLIs, newest first.
- Recognize a session at a glance: short title, last request, folder, age.
- One click to resume, in the right folder and the user's terminal.

## Non-goals

- AI-written summaries (user: "no AI summaries for now").
- Gemini CLI, which the widget does not support and which resumes by list
  position instead of a stable ID.
- Sessions from desktop apps, IDEs, browser extensions or the cloud.
- Searching, renaming, archiving or deleting sessions.
- Detecting that a session is already open in another terminal.

## Anti-goals

- Changing any CLI's data. (SQLite's own temporary `-shm`/`-wal` files and brief
  shared read locks are fine; do not open with `immutable`, which can misread.)
- Sending session text anywhere, logging it, or copying it to the widget's
  own files.
- A list buried in automated runs.
- Slowing the usage view. Nothing is read until Sessions is opened.

## Approaches

- **A. Show what the CLIs already saved (chosen by the user).** Instant, free
  and private. Wording is sometimes rough, because untitled sessions fall back
  to the opening prompt.
- **B. A plus AI-written five-word summaries.** More consistent, but sends
  session text to a model, uses the quota this widget tracks, and takes seconds.
  It can be added later without redoing A.
- **C. Ask each CLI for its list.** Ruled out: no such Claude command was found.

## What it shows

    ≡ [Usage] Sessions                 ⟳ 📌 ⚙ ⌃ ✕

    All · Claude · Codex · Antigravity
    ● Recipe app onboarding screens        2h ago
      last request, cut to one line…
      recipe-app                         [Resume]
    ● Fix login form validation            1d ago
      last request, cut to one line…
      web-store                          [Resume]
                     Show more

- `Usage` and `Sessions` replace the "CLI Usage" heading, so no height is added.
- The dot uses the CLI's accent color. Names follow the user's CLI labels.
- Filter pills: All, then each CLI that is installed and not hidden in Settings.
  A hidden or missing CLI's sessions are not listed. With one CLI, no pills.
- The first 30 sessions matching the filter, then 30 more per "Show more".
- The list scrolls inside the widget: at most 420px high, less on a short screen.
- Tooltip: full title, last request (up to 500 characters), full folder path and
  local date and time.
- Line breaks and repeated spaces in titles and requests become single spaces.
- If the last request is missing or the same as the title, that line is omitted.

### States

| Case | Shows |
|---|---|
| Reading | "Finding sessions…" |
| None found | "No saved sessions found." |
| One CLI cannot be read | The other CLIs' sessions, and one muted line naming it |
| Folder missing or not recorded | Row dimmed, Resume disabled, tooltip says why |
| CLI program not found (only its sign-in file exists) | Resume disabled, tooltip says the CLI was not found |
| Launch fails | The row shows a short error in place of the last request |

## Where the data comes from

All checked on the user's PC on 2026-12-31. Default locations only, as in the
rest of the widget. Databases are opened read-only.

### Claude Code

`~/.claude/projects/<folder>/<session-id>.jsonl`, top level only (subfolders
hold sub-agent runs). 277 files, some over 50 MB, so never read a file whole.

- **Order:** file modified time. Go newest first and stop once the page is full.
- **Keep:** `entrypoint` is `cli`. The rest are SDK or desktop runs (151 of 277).
- **Folder:** first `cwd` in the first 64 KB. It matched the project folder name
  in 40 of 40, and Claude needs the original folder to resume.
- **Title:** in the last 64 KB, the last `custom-title` record (`customTitle`, a
  name set for the session), then the last `ai-title` (`aiTitle`, found in 39 of
  40), otherwise the opening prompt.
- **Last request:** scan backward in 256 KB blocks, up to 16 MB, for the last
  `user` record that has text, is not `isMeta`, `isSidechain` or
  `isCompactSummary`, and does not start with `<` (command and system wrappers) or
  `[Request interrupted`. Compaction summaries matter: they were the last such
  record in 10 of 57 sessions. `message.content` is a
  string or a list of parts; use the `text` parts. Found in 30 of 30, 0.08s total.
- Skip a session only if neither this scan nor the first 64 KB has a prompt. If
  just the last request is out of reach, list it without that line. Skip lines that do not parse: the CLI may
  be halfway through writing one.

### Codex

- **List:** `~/.codex/state_5.sqlite`, table `threads`, where `source='cli'`,
  `archived=0`, and `thread_source` is null or `user`, by `updated_at` descending.
  Leaves 99 of 279. Use the highest-numbered `state_*.sqlite`.
- **Title:** `thread_name` for that id in `~/.codex/session_index.jsonl` (last
  entry wins), then `threads.name`, then `first_user_message`. `threads.title`
  is the whole opening prompt, up to 23,000 characters, so do not use it.
- **Last request:** highest-numbered `thread_history_*.sqlite`, table
  `thread_items`, newest `userMessage` for the thread by `rollout_ordinal`.
  `item_json.content` is a list of parts; use the `text` ones. 40 of 40 in 8 ms.
- **Folder:** `threads.cwd`, without its `\\?\` prefix.
- Do not use `rollout_path`: none of 40 existed as recorded, because the files
  on disk now have different names.

### Antigravity

`~/.gemini/antigravity-cli/conversation_summaries.db`, table
`conversation_summaries`.

- **Keep:** `app_data_dir='antigravity-cli'` and `non_top_level=0`; 56 of 119.
  The rest are the Antigravity app's own conversations and sub-agents. If the
  `non_top_level` column is absent (older versions), use an empty
  `parent_conversation_id`.
- **Order:** `last_modified_time` descending. It is text with 7 decimal places
  and an offset, such as `2026-12-30 00:28:16.2446776+00:00`.
- **Title:** `title` (set on 7 of 56), otherwise the start of `preview`.
- **Second line:** `preview`. Last requests are in a binary format; do not parse it.
- **Folder:** first entry of `workspace_uris`, a JSON list of `file:///` URIs.
- **Hide browser chats:** skip sessions with a workspace under
  `~/.gemini/chrome-bridge/`. These 29 of the 56 come from the user's Chrome
  extension, and their previews start with page context, not a request. That
  leaves 27. (Confirmed by the user.)

### Shortening the opening prompt

When there is no saved title, use the first six words of the first non-empty
line, followed by `…` if anything was cut. If there is no text at all, "Untitled".

## Resuming

| CLI | Command |
|---|---|
| Claude | `claude --resume <id>` |
| Codex | `codex resume <id>` |
| Antigravity | `agy --conversation <id>` |

- The terminal starts in the session's folder. The executable is the full path
  from `CliDetector`, because the widget may have an outdated `PATH`. A CLI
  installed while the widget runs may need a widget restart to be found.
- No permission or sandbox flags are added.
- Session IDs must parse as UUIDs or the session is skipped. Titles and prompts
  never reach a command line. Folder paths are data from disk: pass them as the
  working directory or a separate argument, never inside shell text. macOS is the
  one exception, below.
- Resume is disabled for two seconds after a click, to prevent double launches.

### Terminal setting

A new "Terminal" row in Settings, saved as `Terminal` in `settings.json`.

| Option | Behavior |
|---|---|
| Default | Starts the CLI in a new console; Windows opens it in the user's default terminal app. This is the default |
| Windows Terminal | `wt -d <folder> <cli> …`, which uses its default profile. Listed only if `wt` is found |
| PowerShell | `pwsh` if found, otherwise `powershell`, with `-NoExit` so the shell stays open afterwards |
| Command Prompt | `cmd /k`, which also stays open |

- `wt` treats `;` as a command separator even inside quotes, so escape it as
  `\;` in the folder path.
- An npm-installed CLI can be a `.cmd` file, which has to be run through `cmd`.
- If the saved terminal is no longer installed, use Default.
- On macOS: Terminal (default), or iTerm when installed. Neither takes a folder
  and a command as arguments, so there the path goes into shell text, always
  single-quoted with embedded quotes escaped, and tested as such. The macOS plan
  chooses between AppleScript (asks for permission once) and a temporary
  `.command` file. The two apps share the
  settings format, so an unknown `Terminal` value means the default, not an error
  that resets the user's other settings.

## Opening the view

- Click `Sessions` in the header, or "Sessions…" in the tray menu, which also
  shows the widget. The tray item matters most in the taskbar layout, where the
  widget starts hidden.
- The list is read in the background when the view opens, when the widget is
  shown again with it open, and on `⟳`. It is not polled. Existing rows stay
  until the new ones are ready. `⟳` on Sessions does not refresh usage.
- The Left/Used button is hidden on Sessions. The compact button switches to
  Usage and applies the compact layout.
- Sessions works the same in the Cards, Compact and Taskbar layouts. Settings
  covers either view, and Done returns to the one that was open.
- The widget always starts on Usage.
- In Sessions, the footer shows how many sessions are listed ("30 most recent") in
  place of the refresh time. It is not a total, which would mean opening every file.

## Code

Windows:

- `Services/Sessions/`: one reader per CLI behind a shared interface, a service
  that merges and orders them, title and text shortening. No UI. Each reader
  takes its root folder, so tests can use fixtures.
- `Native/WinSqlite.cs`: small read-only wrapper over `winsqlite3.dll`, which is
  part of Windows. All three databases opened with it, so no package is added.
- `Services/TerminalLauncher.cs`: turns a session and a terminal choice into a
  process start, separate from starting it, so commands can be tested.
- `SessionsView.xaml(.cs)`: a user control for the view. `MainWindow.xaml.cs` is
  already 1,500 lines and should gain only the switching, tray and settings parts.

macOS: the same split, with readers and launcher in `CliUsageCore` and the view
in `CliUsageWidget`, using the system `SQLite3` module.

The README gains the feature, the setting, and what is read from disk.

## Order of work

1. Windows: its own plan and release. The README marks the feature Windows-only
   until macOS has it.
2. macOS: a separate plan, starting with a check of the data locations and formats
   on a Mac, since everything here was checked on Windows only. It cannot be built
   or run on this PC, so it is finished only after a Mac has run its tests and
   tried a resume.

## Done when

- Tests cover each reader against small made-up fixtures: normal, automated,
  archived, untitled, half-written and missing data. Fixtures contain no text
  from real sessions.
- Tests cover merging, hidden CLIs, shortening, old settings files, and the exact
  command for every CLI and terminal, including folders with spaces, quotes, `&`
  and `;`.
- On the user's PC, the first page appears in under a second.
- On the user's PC, one session per CLI resumes in the right folder, and each
  terminal option is tried at least once.
- The view is checked in light and dark themes and in all three layouts.

## Left to the builder

Exact sizes, spacing, wording of tooltips, and file names inside the folders above.
