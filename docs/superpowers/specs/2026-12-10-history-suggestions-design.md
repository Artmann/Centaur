# Folder-aware history suggestions

## Intent

Most of what gets typed into a terminal is a handful of commands that depend on where you are.
In the Code folder it is `cd` into one of a few projects; inside a project it is `bump dev` or
`claude`. Centaur already suggests from history, but it ignores the folder, so the suggestion is
whatever matching command ran most recently anywhere. The goal is for Centaur to suggest the
command you are most likely to want **in this folder**, before you have typed anything, and to
let you pick another one when its first guess is wrong.

## How it works today

- `CommandHistory` (`Centaur.Core.Terminal`) is a flat, de-duplicated list of up to 1000
  strings in `command-history.json` (via `ConfigPaths`). It stores no folder, count or time.
- `SuggestionExtension` records every `CommandSubmittedEvent` and answers
  `ISuggestionProvider.GetSuggestion(input)` with the most recent prefix match.
- `InlineSuggestions` draws the ghost only after the user has typed something
  (`NoteTypedText`). It guesses where the prompt ends from where output stopped
  (`promptEndColumn`), and reconstructs the submitted command by reading the grid on Enter.
- The folder is guessed by `WorkingDirectoryTracker` from typed `cd`-like lines, resolved against
  the global `Settings.LastFolder`, so every pane shares one guess.
- `OscHandler` already parses OSC 7 (`WorkingDirectory`) and OSC 133 (`A`/`B`/`C`/`D;exit`), but
  nothing in the app reads them.
- `Ctrl+R` opens `ReverseSearchOverlay` over the whole history.

## Goals

- Suggestions are ranked for the pane's current folder, falling back to history from everywhere.
- At an empty prompt, the top command for the folder shows as ghost text. `Tab` accepts it, as
  today.
- While a ghost is showing, `Down` opens a short list of alternatives under the prompt.
- Each pane knows its own folder exactly, whatever moved it (`cd`, a script, `z`, a function).
- On first startup, the user's existing PowerShell history is imported so suggestions are useful
  from day one.

## Non-goals

- No counts, "here" or "everywhere" labels, or other metadata in the list. It shows commands only.
- No shell integration for shells other than PowerShell (Windows PowerShell and `pwsh`) in this
  round, beyond keeping today's `cd` guessing as their fallback.
- No change to `Ctrl+R` beyond reading from the new store.
- No syncing history between machines.

## Anti-goals

- Suggestions taken from the wrong folder. A confidently wrong ghost is worse than none, which is
  why exact folder reporting comes first.
- Breaking or replacing the user's own `$PROFILE` or custom prompt.
- Stealing keys from the shell when there is nothing to suggest: `Down` and `Tab` behave exactly
  as they do today unless a ghost is showing.
- Re-importing PowerShell history on later startups, which would duplicate and inflate counts.

## Approaches considered

1. **The shell reports its folder through a prompt hook (chosen).** Centaur starts PowerShell
   with a small integration script that wraps the user's `prompt` function and emits OSC 7 (folder)
   and OSC 133 (prompt boundaries) on every prompt. This makes the folder exact per pane, and it
   also tells Centaur exactly where the prompt ends, which an empty-prompt ghost needs. The cost
   is a script per shell family.
2. **Guess from typed `cd` lines, but per pane.** Cheapest. It still misses any folder change
   that wasn't typed as a `cd`, and it misreads lines that were completed with `Tab` or recalled
   with `Up`. It stays as the fallback for shells without a hook.
3. **Read the folder out of the shell process from Windows.** Works for any shell, but relies on
   undocumented process internals and needs polling. Rejected as too fragile.

The user picked approach 1.

## Design

### Shell integration

- When the resolved shell command is bare `powershell.exe` or `pwsh.exe` (with or without a
  path, and no user-supplied arguments), Centaur launches it with
  `-NoExit -EncodedCommand <integration script>`. The profile still loads first; the script
  then wraps whatever `prompt` function is in effect.
- The script is passed inline rather than as a file (my call). Windows PowerShell 5.1 defaults
  to the `Restricted` execution policy, which blocks dot-sourcing a `.ps1` but not command text,
  so this works without `-ExecutionPolicy Bypass` overriding the user's security setting. It
  also means there is no file to write, copy or keep in step with app updates. The script is an
  embedded resource in `Centaur.App`.
- On each prompt the wrapper emits:
  - OSC 133;D;<exit> for the previous command.
  - OSC 7 with `file://<host>/<path>`, taken from `$PWD` (FileSystem provider only; skipped when
    `$PWD` is a registry or other provider path).
  - OSC 133;A before the user's prompt text and OSC 133;B after it.
- The script turns PSReadLine's own prediction off for that session
  (`Set-PSReadLineOption -PredictionSource None`, guarded so PSReadLine 2.0 without prediction
  support doesn't error). Otherwise `pwsh` 7 draws its own ghost or list on top of Centaur's,
  and its list view also claims `Down`. The user's profile file is not modified.
- Each pane reads its folder from its own `OscHandler.WorkingDirectory`. `ShellChannel.WorkingDirectory`
  prefers the OSC 7 value once one has arrived, and only uses `WorkingDirectoryTracker` for panes
  that never report. The tracker resolves against the pane's own folder, not `Settings.LastFolder`.
  `Settings.LastFolder` is still updated (it decides where new tabs start).
- Session save/restore keeps using the pane's `WorkingDirectory`, so it becomes exact too.
- OSC 133;B, when present, replaces the `promptEndColumn` guess in `InlineSuggestions`. Without it
  the existing heuristic stays.

My call, open to change: the wrapper also emits the command line that actually ran (taken from
`Get-History -Count 1` on the next prompt) in a private OSC sequence, and Centaur records that
instead of the grid reconstruction when it is available. This fixes history entries for lines
completed by PSReadLine's `Tab` or recalled with `Up`, which today record what was visible rather
than what ran. Panes without integration keep recording on Enter as now.

### History store

- `command-history.json` changes from `string[]` to a list of entries:
  `{ command, directory, count, lastUsed }`. `directory` is null for entries whose folder is
  unknown (imported or recorded without integration).
- Recording a command increments the entry for `(command, directory)` and stamps `lastUsed`.
  Matching on command is case-insensitive, matching on directory is case-insensitive with
  trailing separators normalised.
- Cap: 5000 entries, evicting the lowest score when full (my call).
- On load, a file in the old `string[]` format is migrated in place: each string becomes an entry
  with a null directory and count 1, with `lastUsed` spread in the original order so recency
  ranking is preserved.

### Ranking

- Score = frequency weighted by recency decay (for example, `count * 0.5 ^ (ageDays / 14)`); the
  exact curve is the builder's call, tuned by tests.
- Candidates for a given input and folder are the entries whose command starts with the input.
- Entries are grouped by how close their folder is: the current folder first, then each parent
  folder working outwards, then everywhere else (other folders and null-directory entries). So
  `bump dev` run at a project root still comes first from its `src\` and `tests\` subfolders.
  Within a group, rank by score. A command that appears in several groups is listed once, at its
  best position.
- With **empty input**, only the current folder and its parents count. A folder with no history
  of its own, or of its parents', shows no empty-prompt ghost instead of the most-used command
  from everywhere. Once the user types, the "everywhere" group fills in as above.
- `cd` needs no special case. Typing `cd ` in the Code folder lists the `cd <project>` commands
  that were run from there. The builder may drop `cd` candidates whose target no longer exists.

### Empty-prompt ghost

- When a prompt finishes (OSC 133;B), the pane asks for the top candidate with empty input and
  shows it as ghost text.
- Panes without integration get no empty-prompt ghost (my call). There is no reliable signal that
  their prompt has finished, and a timer guess could draw a ghost over a slow command's output.
  They keep today's behaviour: ghost text once the user types, plus the picker list.
- Typing narrows it as today. Any of today's clearing keys still clear it.

### The picker list

- While a ghost is showing, `Down` opens a list under the prompt line (above it if there is no
  room below). The ghost's command is highlighted first. Up to 8 rows (my call).
- `Up`/`Down` move, `Enter` or `Tab` puts the highlighted command on the line without running it,
  `Esc` closes. Typing keeps going to the shell and refilters the list.
- With no ghost showing, `Down` goes to the shell unchanged.
- Visual style follows the reverse-search overlay (same theme brushes and font) but sits anchored
  at the prompt rather than at the bottom of the window.

```
C:\Users\you\Code\centaur> bump dev
  ▸ bump dev
    claude
    git status
    dotnet test
```

### One-time PowerShell history import

- On first startup with the new store (tracked by a flag in the history file), Centaur reads
  PSReadLine's history file and adds each line as an entry with a null directory, counting
  repeats and spreading `lastUsed` by line order.
- Path: `%APPDATA%\Microsoft\Windows\PowerShell\PSReadLine\ConsoleHost_history.txt`. A
  `CENTAUR_PSREADLINE_HISTORY` environment variable overrides it, so `verify-centaur` runs and
  tests import a known file instead of the user's.
- Multi-line entries (lines ending in a backtick continuation) are joined. Blank lines are skipped.
- The import runs once, even if it fails; a missing file counts as an empty import.

### Errors

Every failure is shown as a toast via `INotificationService`, never swallowed:

- Import read failure, a warning: "Could not import your PowerShell history from `<path>`:
  `<reason>`. Suggestions will build up from the commands you run in Centaur."
- Integration launched but no OSC 7 arrived within 10 seconds of the first output, a warning,
  shown once per app session rather than per pane: "Shell integration didn't start in this pane,
  so suggestions here won't know which folder you're in. If your profile replaces the prompt
  after it loads, or the shell exits early, that can stop it." Shells Centaur doesn't integrate
  with get no toast. Running without integration is expected for them, not a failure.
- History load/save failures keep today's messages ("Could not load command history: …",
  "Could not save command history: …").
- A corrupt history file shows the load warning and starts empty, without overwriting the
  corrupt file until the next successful save.

## Decisions from review

- Empty-prompt ghost: from the current folder and its parents only (the user agreed).
- Subfolders inherit their parent folders' history, nearest first (the user agreed).
- PSReadLine prediction is turned off in integrated panes for the session (the user agreed).
- My calls, which the user saw: the script is passed inline; there's no empty-prompt ghost
  without integration; a missing-integration warning shows once per session; `Enter` in the
  list inserts without running; the cap is 5000 entries and the list shows 8 rows.

## Testing and verification

- TDD for the store, migration, ranking, import parsing and OSC 7 URI decoding.
- Update `.claude/skills/verify-centaur/features/command-history.md` with the empty-prompt ghost,
  the picker list and the import, in the same commit as the feature. Each run needs its own
  `CENTAUR_PSREADLINE_HISTORY` file.
- Drive it in the real window: cd into two folders in two panes, check that each pane's ghost
  differs, open the list with `Down`, and pick an entry.

## Left to the builder

- The exact recency curve and the score formula's constants.
- Where the picker list's code lives (a new overlay beside `ReverseSearchOverlay` is the
  expected shape).
- How `PtyOptions` grows the extra launch arguments.
