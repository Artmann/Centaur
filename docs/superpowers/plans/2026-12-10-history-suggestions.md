# Folder-Aware History Suggestions Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Suggest the command you most likely want in the pane's current folder, as ghost text at
an empty prompt, with a `Down`-opened list of alternatives, fed by a folder-aware history that
imports PowerShell's history once.

**Architecture:** PowerShell is launched with an inline integration script that reports the
folder (OSC 7), prompt boundaries (OSC 133) and the command that actually ran (OSC 633;E).
`CommandHistory` becomes a list of `(command, directory, count, lastUsed)` entries, ranked by
folder closeness then frecency. Each pane owns its own suggestion state, so the ghost and the
new list are per pane.

**Tech Stack:** .NET / C#, Avalonia 11.2.3, SkiaSharp render overlays, ConPTY, xUnit, Windows
PowerShell 5.1 and `pwsh` 7.

**Spec:** `docs/superpowers/specs/2026-12-10-history-suggestions-design.md`

## Global Constraints

- No CONSTANT_CASE; braces on every control statement; `dotnet csharpier format .` before each
  commit; `dotnet build` (analyzers) and `dotnet roe .` must pass.
- TDD: each task's failing test comes first.
- Every failure is shown via `INotificationService.Show`, never swallowed. Exact copy:
  - Import: `Could not import your PowerShell history from {path}: {reason}. Suggestions will build up from the commands you run in Centaur.`
  - Missing integration (once per app session, 10 s after a pane's first output with no OSC 7):
    `Shell integration didn't start in this pane, so suggestions here won't know which folder you're in. If your profile replaces the prompt after it loads, or the shell exits early, that can stop it.`
  - Load/save keep `Could not load command history: …` / `Could not save command history: …`.
- State files go through `ConfigPaths`; the import path is overridable by `CENTAUR_PSREADLINE_HISTORY`.
- History cap 5000 entries; list shows at most 8 rows; no counts or labels in the list.
- Score = `count * Math.Pow(0.5, ageDays / 14.0)`.
- Commits use Conventional Commits, no Claude attribution.
- Update `.claude/skills/verify-centaur/features/command-history.md` in the commit that changes
  the behaviour it describes.

## Review Focus

- Two split panes in different folders at the same time: each shows its own ghost; typing in
  one never moves or replaces the other's. (Task 7 test.)
- `cd centaur` run from `C:\Code` is recorded under `C:\Code`, the folder it ran in, not
  `C:\Code\centaur` where the next prompt lands. (Task 6 test.)
- Pressing Enter on an empty line, or Ctrl+C at the prompt, must not re-record the previous
  command. (Task 5 test.)
- OSC 7 paths with spaces, `%20`, non-ASCII letters, and UNC shares decode to the real Windows
  path. (Task 4 test.)
- `C:\Code`, `c:\code\` and `C:/Code` are the same folder for recording and ranking. (Task 1 test.)

---

## File Structure

- `src/Centaur.Core/Terminal/HistoryEntry.cs` (new): the persisted record.
- `src/Centaur.Core/Terminal/CommandHistory.cs` (rewrite): entries, recording, migration,
  ranking, import flag, a lock (it is read from the PTY thread).
- `src/Centaur.Core/Terminal/HistoryRanking.cs` (new): folder closeness and frecency, pure.
- `src/Centaur.Core/Terminal/PowerShellHistoryImport.cs` (new): parse PSReadLine's file.
- `src/Centaur.Core/Terminal/OscCwd.cs` (new): decode an OSC 7 `file://` URI.
- `src/Centaur.Core/Terminal/OscHandler.cs` (modify): events for 7, 133;B and 633;E.
- `src/Centaur.App/ShellIntegration.ps1` (new, EmbeddedResource) and
  `src/Centaur.App/ShellIntegration.cs` (new): the script and the launch arguments.
- `src/Centaur.App/ShellChannel.cs`, `TerminalInput.cs`, `InlineSuggestions.cs`,
  `TerminalControl.cs`, `SuggestionExtension.cs`, `App.axaml.cs`, `TerminalServices.cs`
  (modify).
- `src/Centaur.Core/Terminal/SuggestionListState.cs` (new) and
  `src/Centaur.Rendering/SuggestionListOverlay.cs` (new): the picker list.

---

### Task 1: Folder-aware history store

**Files:**
- Create: `src/Centaur.Core/Terminal/HistoryEntry.cs`
- Modify: `src/Centaur.Core/Terminal/CommandHistory.cs`
- Test: `tests/Centaur.Tests/CommandHistoryTests.cs` (rewrite the `FindMatch` tests; they move to Task 2)

**Interfaces:**
- Produces:
  - `public sealed record HistoryEntry(string Command, string? Directory, int Count, DateTime LastUsed);`
  - `public sealed class HistoryDocument { List<HistoryEntry> Entries; bool ImportedPowerShellHistory; }`
  - `CommandHistory(string? filePath = null, Action<Exception>? onError = null, Func<DateTime>? clock = null)`
  - `void Record(string command, string? directory)`; `IReadOnlyList<HistoryEntry> Entries { get; }` (snapshot copy);
    `IReadOnlyList<string> GetAll()` (distinct commands, oldest `LastUsed` first, as reverse search expects);
    `bool ImportedPowerShellHistory { get; set; }`; `void Load()`; `void Save()`.
  - `static string? CommandHistory.NormalizeDirectory(string? path)`: full path, `/`→`\`, trailing
    separators trimmed except on a drive root (`C:\`), null/blank → null.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] Record_SameCommandAndFolder_IncrementsCountAndStampsTime()
    // clock t0 then t1; Record("claude", @"C:\Code\centaur") twice
    // → one entry, Count 2, LastUsed t1
[Fact] Record_SameCommandOtherFolder_IsSeparateEntry()
[Fact] Record_FolderSpellings_AreOneFolder()   // Review Focus
    // Record("x", @"C:\Code"); Record("x", @"c:\code\"); Record("x", "C:/Code") → one entry, Count 3
[Fact] Record_CommandMatchIsCaseInsensitive_KeepsLatestSpelling()
[Fact] Record_Blank_IsIgnored()
[Fact] Record_OverCap_EvictsLowestScore()
    // 5000 entries, oldest one has Count 1 and LastUsed 1 year ago; record a new one
    // → 5000 entries, the old one gone
[Fact] Load_OldStringArrayFile_MigratesInOrder()
    // file contains ["a","b","c"] → 3 entries, Directory null, Count 1, LastUsed strictly
    //   increasing a<b<c, ImportedPowerShellHistory false
[Fact] SaveThenLoad_RoundTripsEntriesAndImportFlag()
[Fact] Load_CorruptFile_ReportsErrorAndStartsEmpty()
```

- [ ] **Step 2: Run** `dotnet test --filter CommandHistoryTests`. Expected: FAIL (types missing).
- [ ] **Step 3: Implement.** Detect the old format by peeking the JSON root (`[` → `string[]`,
  `{` → `HistoryDocument`), so read the file through `JsonDocument` rather than
  `JsonFileStore<T>.Load` for the migration branch; keep `JsonFileStore<HistoryDocument>` for saves.
  Migrated entries get `LastUsed = clock() - (n - i) seconds`. Guard every member with one lock.
- [ ] **Step 4: Run** `dotnet test --filter CommandHistoryTests`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(history): remember the folder, count and time of each command`

### Task 2: Ranking

**Files:**
- Create: `src/Centaur.Core/Terminal/HistoryRanking.cs`
- Modify: `src/Centaur.Core/Terminal/CommandHistory.cs` (delegate to it)
- Test: `tests/Centaur.Tests/HistoryRankingTests.cs`

**Interfaces:**
- Consumes: `HistoryEntry`, `CommandHistory.NormalizeDirectory`.
- Produces: `static IReadOnlyList<string> HistoryRanking.Rank(IEnumerable<HistoryEntry> entries, string input, string? directory, DateTime now, int limit)`
  and `IReadOnlyList<string> CommandHistory.Suggest(string input, string? directory, int limit)`
  (uses the clock). Remove `FindMatch`.

Grouping: closeness 0 = same folder, 1..n = n-th ancestor, then "everywhere" (other folders and
null). Prefix match is case-insensitive and requires `command.Length > input.Length`. Each
command appears once, at its best (lowest group, then highest score). With blank `input`, the
everywhere group is excluded.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] Rank_CurrentFolderBeatsEverywhere_EvenWithLowerScore()
[Fact] Rank_ParentFolderBeatsEverywhere_NearestParentFirst()
    // bump dev in C:\Code\centaur, claude in C:\Code; query from C:\Code\centaur\src with ""
    // → ["bump dev", "claude"]
[Fact] Rank_WithinGroup_FrecencyOrders()
    // A: Count 10, 28 days old (score 2.5); B: Count 3, today (3) → [B, A]
[Fact] Rank_EmptyInput_ExcludesEverywhere()
    // only null-directory and sibling-folder entries → empty list
[Fact] Rank_TypedInput_FallsBackToEverywhere()
[Fact] Rank_DuplicateAcrossGroups_AppearsOnceAtBest()
[Fact] Rank_ExactInput_IsNotSuggested()   // "claude" typed → "claude" not offered
[Fact] Rank_NotAChildByStringPrefix()      // C:\Code2 is not under C:\Code
[Fact] Rank_RespectsLimit()
```

- [ ] **Step 2: Run** `dotnet test --filter HistoryRankingTests`. Expected: FAIL.
- [ ] **Step 3: Implement** `HistoryRanking.Rank`.
- [ ] **Step 4: Run** `dotnet test --filter "HistoryRankingTests|CommandHistoryTests"`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(history): rank suggestions by folder, then by how often and how recently`

### Task 3: One-time PowerShell history import

**Files:**
- Create: `src/Centaur.Core/Terminal/PowerShellHistoryImport.cs`
- Modify: `src/Centaur.Core/Terminal/ConfigPaths.cs` (add `PowerShellHistoryFile`),
  `src/Centaur.App/SuggestionExtension.cs`
- Test: `tests/Centaur.Tests/PowerShellHistoryImportTests.cs`, `tests/Centaur.Tests/ConfigPathsTests.cs`

**Interfaces:**
- Consumes: `CommandHistory.ImportedPowerShellHistory`, a new
  `void CommandHistory.Import(IReadOnlyList<string> commands)` (added here: each distinct command
  → `Directory null`, `Count` = occurrences, `LastUsed` spread by its last position, never
  below an existing entry's).
- Produces: `static IReadOnlyList<string> PowerShellHistoryImport.Parse(IEnumerable<string> lines)`;
  `static string ConfigPaths.PowerShellHistoryFile` (`CENTAUR_PSREADLINE_HISTORY`, else
  `%APPDATA%\Microsoft\Windows\PowerShell\PSReadLine\ConsoleHost_history.txt` via
  `SHGetKnownFolderPath`-backed `SpecialFolder.ApplicationData`, which is correct here because
  it is the user's real PowerShell, not Centaur state).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] Parse_SkipsBlankLines()
[Fact] Parse_JoinsBacktickContinuations()
    // ["Get-Thing `", "  -Flag", "ls"] → ["Get-Thing `\n  -Flag", "ls"]
[Fact] Parse_KeepsDuplicates()   // counting happens in Import
[Fact] Import_CountsRepeats_AndOrdersByLastOccurrence()
[Fact] Activate_ImportsOnce_ThenSetsFlag()          // SuggestionExtension with temp files
[Fact] Activate_MissingFile_SetsFlagWithoutToast()
[Fact] Activate_UnreadableFile_ShowsImportToast_AndSetsFlag()
    // exact Global Constraints copy, Warning severity
[Fact] PowerShellHistoryFile_HonoursOverride()
```

- [ ] **Step 2: Run** `dotnet test --filter "PowerShellHistoryImportTests|ConfigPathsTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.** Run the import in `SuggestionExtension.ActivateAsync` after `Load`,
  then `Save`. Read the file with `FileShare.ReadWrite` (PSReadLine holds it open).
- [ ] **Step 4: Run** the same filter. Expected: PASS.
- [ ] **Step 5: Update** `.claude/skills/verify-centaur/control-centaur.ps1` `launch` to set
  `CENTAUR_PSREADLINE_HISTORY` to `<run>/config/psreadline-history.txt` (created empty) and
  mention it in `features/command-history.md`.
- [ ] **Step 6: Commit** `feat(history): import PowerShell's history the first time Centaur starts`

### Task 4: OSC plumbing

**Files:**
- Create: `src/Centaur.Core/Terminal/OscCwd.cs`
- Modify: `src/Centaur.Core/Terminal/OscHandler.cs`
- Test: `tests/Centaur.Tests/VtParserOscCwdTests.cs`, `tests/Centaur.Tests/VtParserSemanticPromptTests.cs`

**Interfaces:**
- Produces:
  - `static string? OscCwd.ToPath(string payload)`: `file://host/C:/a%20b` → `C:\a b`;
    `file://server/share/x` (no drive) → `\\server\share\x`; non-`file` or blank → null.
  - On `OscHandler` (raised on the PTY thread, buffer lock held):
    `event Action<string>? WorkingDirectoryReported` (decoded path, only when `ToPath` succeeds),
    `event Action? PromptEnded` (133;B), `event Action<string>? CommandReported` (633;E,
    unescaped: `\\`→`\`, `\xHH`→char).

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory] ToPath_Decodes(payload, expected)   // Review Focus
    // "file://PC/C:/Users/me/My%20Code" → @"C:\Users\me\My Code"
    // "file://PC/C:/Users/me/Kod/Åsa"   → @"C:\Users\me\Kod\Åsa"
    // "file://PC/C:/"                   → @"C:\"
    // "file://server/share/proj"        → @"\\server\share\proj"
    // "http://x/y", "", "garbage"       → null
[Fact] Osc7_RaisesWorkingDirectoryReported()
[Fact] Osc133B_RaisesPromptEnded()
[Fact] Osc633E_RaisesCommandReported_Unescaped()
    // "\x1b]633;E;git commit -m \\x3bfix\\x3b\a" → "git commit -m ;fix;"
```

- [ ] **Step 2: Run** `dotnet test --filter "VtParserOscCwdTests|VtParserSemanticPromptTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.** 633 goes in the `Handle` switch beside 133; only the `E` sub-command
  is handled.
- [ ] **Step 4: Run** the same filter. Expected: PASS.
- [ ] **Step 5: Commit** `feat(terminal): surface folder, prompt-end and command reports from the shell`

### Task 5: PowerShell integration script and launch

**Files:**
- Create: `src/Centaur.App/ShellIntegration.ps1` (EmbeddedResource in `Centaur.App.csproj`),
  `src/Centaur.App/ShellIntegration.cs`
- Modify: `src/Centaur.App/ShellChannel.cs` (pass `arguments` to `PtyOptions`)
- Test: `tests/Centaur.Tests/ShellIntegrationTests.cs`

**Interfaces:**
- Produces: `static string ShellIntegration.Script { get; }`;
  `static string[]? ShellIntegration.ArgumentsFor(string shellCommand)` returning
  `["-NoExit", "-EncodedCommand", <base64 of UTF-16LE Script>]` when the command is exactly
  `powershell`/`pwsh` with optional `.exe` and optional (quoted) directory, else null;
  `ShellChannel.IsIntegrationRequested { get; }`.

The script, which must stay under ~6 KB so the encoded command line stays far below 32767 chars:
- Keeps the existing `prompt` as `$global:__centaurPrompt` and records the current
  `(Get-History -Count 1).Id`.
- If `Set-PSReadLineOption` has a `PredictionSource` parameter, sets it to `None`.
- Defines `global:prompt` that captures `$?`/`$LASTEXITCODE` first, then returns, in order:
  OSC 133;D;exit, OSC 633;E;<escaped CommandLine> only when the last history Id changed,
  OSC 7 `file://$env:COMPUTERNAME/<ProviderPath with / separators, percent-encoded>` only when
  `$PWD.Provider.Name -eq 'FileSystem'`, OSC 133;A, the original prompt's output, OSC 133;B.
  Escape for 633;E: `\`→`\\`, `;` and chars < 0x20 → `\xHH`.
- Restores `$global:LASTEXITCODE` before returning.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory] ArgumentsFor_RecognisesBarePowerShell(cmd)
    // "powershell.exe", "pwsh", "PWSH.EXE", @"C:\Program Files\PowerShell\7\pwsh.exe",
    // "\"C:\\Program Files\\PowerShell\\7\\pwsh.exe\""
[Theory] ArgumentsFor_LeavesOthersAlone(cmd)   // "cmd.exe", "pwsh -NoLogo", "bash", "wsl.exe"
[Fact] ArgumentsFor_DecodesBackToScript()
[Fact] EncodedCommand_FitsCommandLine()        // total length < 8000
// Real ConPTY, Windows PowerShell 5.1 (skip when powershell.exe is absent):
[Fact] Integration_ReportsFolderAndPromptEnd_InStartingFolder()
    // start in a temp dir; within 15 s output contains OSC 7 decoding to that dir, and 133;B
[Fact] Integration_ReportsCommand_ThenNewFolder()
    // write "cd sub\r"; next prompt has 633;E "cd sub" before OSC 7 for <tmp>\sub
[Fact] Integration_EmptyEnter_DoesNotReReport()  // Review Focus
    // after one command, write "\r" twice; exactly one 633;E in total
[Fact] Integration_KeepsUserPrompt()
    // prepend "function prompt { 'MINE> ' }" to Script; output contains "MINE> " between 133;A and 133;B
```

Feed PTY output through a `VtParser` and subscribe to the Task 4 events, rather than matching
raw bytes.

- [ ] **Step 2: Run** `dotnet test --filter ShellIntegrationTests`. Expected: FAIL.
- [ ] **Step 3: Implement** the script, `ShellIntegration`, and have `ShellChannel.Start` pass
  `ShellIntegration.ArgumentsFor(command)`.
- [ ] **Step 4: Run** `dotnet test --filter ShellIntegrationTests`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(shell): have PowerShell report its folder and prompt to Centaur`

### Task 6: Per-pane folder and recording with the folder

**Files:**
- Modify: `src/Centaur.Core/Hosting/TerminalHooks.cs`, `src/Centaur.App/ShellChannel.cs`,
  `src/Centaur.App/TerminalInput.cs`, `src/Centaur.App/TerminalControl.cs`,
  `src/Centaur.App/SuggestionExtension.cs`, `src/Centaur.App/WorkingDirectoryTracker.cs` (no
  signature change; callers pass the pane's folder)
- Test: `tests/Centaur.Tests/ShellChannelFolderTests.cs`, `tests/Centaur.Tests/SuggestionExtensionTests.cs`

**Interfaces:**
- Consumes: Task 4 events, Task 5 `IsIntegrationRequested`, Task 1 `Record`.
- Produces:
  - `public record CommandSubmittedEvent(string Command, string? Directory = null);`
  - `ShellChannel.NoteReportedDirectory(string path)`: sets `WorkingDirectory`, `IsIntegrated = true`,
    updates `Settings.LastFolder`, raises `WorkingDirectoryChanged`.
  - `ShellChannel.IsIntegrated { get; }`.
  - `ShellChannel.NoteCommandSubmitted(string command)` resolves against `WorkingDirectory`
    (falling back to `Settings.LastFolder` only while the pane's folder is still null) and does
    nothing when `IsIntegrated`.
  - `TerminalInput` publishes `CommandSubmittedEvent(cmd, shell.WorkingDirectory)` on Enter and
    in `RunCommand` only when `!shell.IsIntegrated`. When integrated, `TerminalControl` publishes
    on `CommandReported` with `shell.WorkingDirectory` read **before** the following OSC 7
    updates it (the script emits 633;E before 7). Marshal to the UI thread with `Dispatcher.UIThread.Post`.
  - Missing-integration toast: when `IsIntegrationRequested`, start a 10 s timer at first output;
    if no OSC 7 by then, show the Global Constraints copy once per process (a static flag).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] Recorded_CdCommand_UsesFolderItRanIn()        // Review Focus
    // pane at C:\Code: CommandReported("cd centaur") then WorkingDirectoryReported(C:\Code\centaur)
    // → event Directory == @"C:\Code"
[Fact] Integrated_EnterDoesNotPublish()
[Fact] NotIntegrated_EnterPublishesWithPaneFolder()
[Fact] Tracker_ResolvesAgainstPaneFolder_NotLastFolder()
[Fact] TwoPanes_KeepSeparateFolders()
[Fact] ReportedDirectory_UpdatesLastFolder()
[Fact] SuggestionExtension_RecordsDirectory()
```

- [ ] **Step 2: Run** `dotnet test --filter "ShellChannelFolderTests|SuggestionExtensionTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.** The 10 s timer can be a `DispatcherTimer`; keep it out of the unit
  tests by injecting the "show once" decision behind a small method the tests call directly.
- [ ] **Step 4: Run** the full suite `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `fix(terminal): track each pane's folder from the shell instead of guessing`

### Task 7: Per-pane ghost and the empty-prompt suggestion

**Files:**
- Modify: `src/Centaur.Core/Hosting/ISuggestionProvider.cs`, `src/Centaur.App/SuggestionExtension.cs`,
  `src/Centaur.App/InlineSuggestions.cs`, `src/Centaur.App/TerminalControl.cs`,
  `src/Centaur.App/TerminalServices.cs`, `src/Centaur.App/App.axaml.cs`
- Test: `tests/Centaur.Tests/InlineSuggestionsTests.cs`, `tests/Centaur.Tests/AppServiceGraphTests.cs`

**Interfaces:**
- Consumes: `CommandHistory.Suggest`, `OscHandler.PromptEnded`, `ShellChannel.WorkingDirectory`.
- Produces:
  - `ISuggestionProvider.GetSuggestions(string input, string? directory, int limit) : IReadOnlyList<string>`
    replacing `GetSuggestion`.
  - `InlineSuggestions(SuggestionState, VtParser, object bufferLock, Action markDirty, Func<string?> directory)`.
  - `InlineSuggestions.NotePromptEnded()`: sets `promptEndColumn` from the cursor,
    `awaitingPrompt = false`, refreshes with empty input. Empty input is allowed in `Refresh`
    only on this path; typed-input behaviour is unchanged.
  - `IReadOnlyList<string> InlineSuggestions.Candidates(int limit)` for Task 8.
  - `SuggestionState` and `SuggestionOverlay` are created per `TerminalControl` and appended to
    the overlay list in `Render`; their DI singletons and `TerminalServices.Suggestions` are removed.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] PromptEnded_ShowsTopCommandForFolder_AtCursor()
[Fact] PromptEnded_NoFolderHistory_ShowsNothing()
[Fact] PromptEnded_OnAlternateScreen_ShowsNothing()
[Fact] Typing_NarrowsTheEmptyPromptGhost()
[Fact] TwoPanes_GhostsAreIndependent()   // Review Focus: two InlineSuggestions, two states
[Fact] NoIntegration_NoGhostUntilTyped()
[Fact] ServiceGraph_StillResolves()      // existing AppServiceGraphTests after DI removal
```

- [ ] **Step 2: Run** `dotnet test --filter "InlineSuggestionsTests|AppServiceGraphTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.** Wire `surface.Parser.Osc.PromptEnded += suggestions.NotePromptEnded`
  in `TerminalControl`.
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(suggestions): suggest this folder's usual command at an empty prompt`

### Task 8: The picker list

**Files:**
- Create: `src/Centaur.Core/Terminal/SuggestionListState.cs`,
  `src/Centaur.Rendering/SuggestionListOverlay.cs`
- Modify: `src/Centaur.App/TerminalControl.cs` (shortcuts and per-pane overlay),
  `src/Centaur.App/TerminalInput.cs`, `src/Centaur.App/InlineSuggestions.cs`
- Test: `tests/Centaur.Tests/SuggestionListStateTests.cs`, `tests/Centaur.Tests/SuggestionListRoutingTests.cs`

**Interfaces:**
- Consumes: `InlineSuggestions.Candidates(8)`, `TerminalInput` send path.
- Produces:
  - `SuggestionListState`: `bool IsOpen`; `IReadOnlyList<string> Items`; `int Selected`;
    `int AnchorColumn, AnchorRow`; `void Open(IReadOnlyList<string> items, int column, int row)`;
    `void Move(int delta)` (clamped, no wrap); `void Refill(IReadOnlyList<string> items)` (keeps
    the selected command if still present, else 0; closes when empty); `void Close()`;
    `(snapshot) Read()` under a lock.
  - `SuggestionListOverlay : IRenderOverlay` draws up to 8 rows below the anchor row, or above
    it when they don't fit; colours from the theme as the reverse-search overlay uses them;
    commands only.
  - Shortcut routing (`KeyShortcutTable`, `Func<bool>` so unclaimed keys fall through):
    `Down` opens when a ghost is showing; while open, `Up`/`Down` move, `Enter`/`Tab` send
    `selected[typed.Length..]` (no `\r`) and close, `Esc` closes. Typed text goes to the shell
    and calls `Refill`. `Back`, `Delete`, `Left`, `Home`, `End`, Ctrl combinations and Enter
    with the list closed behave as today and close the list.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] Open_SelectsFirst_WhichIsTheGhost()
[Fact] Move_ClampsAtEnds()
[Fact] Refill_KeepsSelectionWhenPresent_ElseFirst_ClosesWhenEmpty()
[Fact] Down_WithoutGhost_FallsThroughToShell()
[Fact] Down_WithGhost_OpensList_AndSendsNothing()
[Fact] Enter_InsertsRemainder_WithoutRunning()   // sent bytes have no '\r'
[Fact] Esc_ClosesAndSendsNothing()
[Fact] Backspace_ClosesListAndReachesShell()
```

- [ ] **Step 2: Run** `dotnet test --filter "SuggestionListStateTests|SuggestionListRoutingTests"`. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `dotnet test`. Expected: PASS.
- [ ] **Step 5: Commit** `feat(suggestions): open a list of alternatives with Down`

### Task 9: Reverse search, feature map and real-window verification

**Files:**
- Modify: `src/Centaur.App/TerminalOverlays.cs` (uses `GetAll()`, unchanged signature),
  `.claude/skills/verify-centaur/features/command-history.md`

- [ ] **Step 1: Update the feature file** with sub-features `hist-folder` (per-pane folder),
  `hist-empty-ghost`, `hist-list`, `hist-import`, each with a recipe: two tabs `cd` into two
  different `<run>/workdir` subfolders, run a distinct command in each, open a new prompt in each
  and screenshot both ghosts; press `Down` and screenshot the list; `Enter` and confirm the line
  holds the command without running. Gotchas to record: `Enter` in the list inserts while `Enter`
  in `Ctrl+R` runs; the import runs once per run's config dir.
- [ ] **Step 2: Drive it** with the `verify-centaur` skill and keep the screenshots under
  `.verify/<runId>/artifacts/`. Expected: each tab's ghost is its own folder's command; the list
  shows commands only; `command-history.json` has entries with `directory` set.
- [ ] **Step 3: Run** `dotnet csharpier check .`, `dotnet build`, `dotnet test`, `dotnet roe .`. Expected: all clean.
- [ ] **Step 4: Commit** `docs(verify): map folder-aware suggestions and the history list`
