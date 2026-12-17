# Command history

Commands submitted in any pane are recorded in one shared history file. Two features read it: an
inline ghost suggestion that completes what the user is typing and is accepted with `Tab`, and a
reverse-search overlay opened with `Ctrl+R` that filters history as the user types and runs the
chosen command.

## Sub-features

- `hist-record` appends a submitted command to the shared history, together with the folder the
  pane was in when it ran.
- `hist-folder` keeps each pane's own folder. An integrated PowerShell pane takes it from the
  shell's OSC 7 report at every prompt and records commands from the shell's OSC 633;E report;
  any other shell falls back to reading `cd` off the submitted line, relative to that pane.
- `hist-share` makes a command typed in one pane visible to every other pane and tab.
- `hist-suggest` shows the rest of a matching past command as ghost text while typing, ranking
  commands run in this pane's folder first, then its parent folders, then anywhere.
- `hist-empty-ghost` shows this folder's most-used command as ghost text at an empty prompt, as soon
  as an integrated shell finishes drawing it. Only commands run in this folder or a parent of it
  qualify; a folder with no history gets no ghost.
- `hist-import` seeds the history once from PowerShell's own PSReadLine history file, as
  folder-less entries, the first time Centaur starts with a given config directory.
- `hist-pane` keeps each pane's ghost its own: two split panes in different folders each show
  their own suggestion, and typing in one never moves the other's.
- `hist-accept` completes the line on `Tab`.
- `hist-list` opens a list of up to 8 alternative commands - commands only, no counts or
  labels - under the prompt on `Down` while a ghost is showing, including the empty-prompt ghost (above the prompt when there is no room below). `Up`/`Down` move the
  highlight and the ghost follows it; `Enter` or `Tab` puts the highlighted command on the line
  without running it; `Esc` closes the list. Typing refilters it. With no ghost, `Down` reaches
  the shell unchanged.
- `hist-search` opens the reverse-search overlay on `Ctrl+R` and filters it by query. `Ctrl+R`
  only opens it while an integrated shell sits at its prompt; with a command running, a
  full-screen program up, or a shell without integration, `Ctrl+R` reaches the program as `0x12`
  for its own reverse search. `Ctrl+Shift+R` opens the overlay whatever is running.
- `hist-run` runs the selected entry on Enter and closes the overlay.

## How to get to it (user POV)

- Start typing a command that was run before, and press `Tab` to accept the ghost completion.
- With a ghost showing, press `Down` to pick a different past command from a short list, then
  `Enter` or `Tab` to put it on the line.
- Press `Ctrl+R` at a prompt, type to filter, move with `Up`/`Down`, press Enter to run or `Esc`
  to dismiss. Inside a program that wants `Ctrl+R` itself (`wsl`, `ssh`, a REPL), press
  `Ctrl+Shift+R` instead.

## Driving it with control-centaur.ps1

Preconditions:

- `& $c doctor` reports `healthy: True`.
- At least one command has been submitted this run, so history is not empty. The
  [run a command](./run-command.md) recipe leaves
  `'centaur-verified' | Set-Content marker.txt` in history.
- `<run>/config/command-history.json` is the run's own file, not the user's.
- `launch` points `CENTAUR_PSREADLINE_HISTORY` at an empty `<run>/config/psreadline-history.txt`, so the
  one-time import of PowerShell's history reads that file and never the user's own.

- **Confirm the command was recorded.** Run `& $c state`. The `command-history.json` dump lists
  the submitted command.
- **Open reverse search from another pane.** Switch tabs so the query cannot be answered by the
  pane's own scrollback: `& $c key -Combo ctrl+t`, wait ~2s, `& $c focus`, then
  `& $c key -Combo ctrl+r`, and `& $c shot -Name 40-reverse-search`. An overlay fills the bottom
  of the window: the matching command on a highlighted row near client y `732`, a
  `Type to search...` input at y `772`, and a `1 / 1` counter at the right. Seeing the first
  tab's command in the second tab is the proof that history is shared, not per-pane.
- **Let a running program keep Ctrl+R.** Run `cmd` at the prompt, wait ~2s, then
  `& $c key -Combo ctrl+r` and `& $c shot -Name 39a-ctrl-r-passthrough`: no overlay opens,
  because the command `cmd` is still running and never marks a prompt. `& $c key -Combo
  ctrl+shift+r` and `& $c shot -Name 39b-ctrl-shift-r`: the overlay opens anyway. Dismiss it
  with `escape`, then type `exit` and Enter to get back to PowerShell before the steps below.
- **Filter it.** Run `& $c type -Text "marker"` and `& $c shot -Name 41-search-filtered`. The
  counter still shows a match and the row is still listed.
- **Filter it to nothing.** Run `& $c type -Text "zzzz"` and
  `& $c shot -Name 42-search-empty`. The counter reads `0 / 1` and no rows are listed.
- **Dismiss.** Run `& $c key -Combo escape` then `& $c shot -Name 43-search-closed`. The overlay
  is gone and the prompt is visible again.
- **Run an entry from history.** Reopen and commit: `& $c key -Combo ctrl+r`,
  `& $c type -Text "marker"`, `& $c key -Combo enter`, wait ~2s, then
  `& $c shot -Name 44-history-run`. Enter **runs** the selected command, it does not merely
  insert it - the overlay closes and the command is echoed at the prompt and executed. Delete
  `<run>/workdir/marker.txt` first so its reappearance is the off-screen proof.
- **Accept a ghost suggestion.** Type a prefix of a past command one character at a time:
  `foreach ($ch in "'centaur".ToCharArray()) { & $c type -Text "$ch" -Settle 150 }`, then `& $c shot -Name 45-ghost`. The remainder of the past command is drawn dimmed after the
  caret. Run `& $c key -Combo tab` and `& $c shot -Name 46-ghost-accepted`; the dimmed text
  becomes real input on the line.
- **Pick an alternative from the list.** Needs two recorded commands sharing a prefix: run
  `'centaur-one' | Set-Content one.txt` and `'centaur-two' | Set-Content two.txt` in
  `<run>/workdir`. Type `'centaur` one character at a time (see Gotchas), then `& $c key -Combo down` and
  `& $c shot -Name 48-suggestion-list`. A bordered list sits on the rows under the prompt, its
  commands lined up under the typed `'centaur`, the first row highlighted with a blue bar on its
  left, and the ghost after the caret matches that row. `& $c key -Combo down` then
  `& $c shot -Name 49-list-moved`: the highlight is on the second row and the ghost changed
  with it. `& $c key -Combo enter` then `& $c shot -Name 50-list-accepted`: the list is gone,
  the chosen command is on the line in full, and it has **not** run (no new prompt below it).
  Clear the line with `& $c key -Combo escape` before moving on.
- **Close it without picking.** Type a prefix again, one character at a time, `& $c key -Combo down`, then
  `& $c key -Combo escape` and `& $c shot -Name 51-list-closed`. The list is gone, the line
  holds only what was typed, and the ghost shows the best match again.
- **See the empty-prompt suggestion.** After `'centaur-verified' | Set-Content marker.txt` has
  run in `<run>/workdir`, press Enter on an empty line so a fresh prompt is drawn, then
  `& $c shot -Name 47-prompt-ghost`. A whole command run in this folder - the most-used one,
  which is the marker command when it is the only one - is drawn dimmed right after the
  prompt, before anything is typed. `& $c key -Combo tab` accepts it like any other ghost.
- **Confirm the folder was recorded.** In `<run>/workdir` run `mkdir sub` then `cd sub`, and
  read `& $c state`. The `cd sub` entry's `Directory` is `<run>/workdir`, the folder it ran in,
  not `<run>/workdir/sub` where the next prompt lands.
- **Each tab suggests its own folder's command.** In the first tab run `mkdir sub | Out-Null`,
  `cd sub` and `'in-sub' | Set-Content subfile.txt`. Open a second tab (`& $c key -Combo ctrl+t`,
  wait ~3s, `& $c focus`) and run `mkdir other | Out-Null`, `cd other` and
  `'in-other' | Set-Content otherfile.txt`. Press Enter on the empty line for a fresh prompt and
  `& $c shot -Name 52-ghost-other`: the dimmed ghost after the prompt is
  `'in-other' | Set-Content otherfile.txt`. `& $c key -Combo ctrl+1`, `& $c focus`, Enter on the
  empty line, and `& $c shot -Name 53-ghost-sub`: this tab's ghost is
  `'in-sub' | Set-Content subfile.txt`. Neither tab shows the other's command.
- **Open the list at an empty prompt.** In the `sub` tab, with the ghost showing and nothing
  typed, `& $c key -Combo down` and `& $c shot -Name 54-empty-prompt-list`. The list's rows
  are bare commands - this folder's first, then its parent's - with no counts, scores or
  folder labels, and `'in-other'` from the sibling folder is absent. `& $c key -Combo enter`
  and `& $c shot -Name 55-empty-list-accepted`: the highlighted command is on the line in full
  and has **not** run. Clear it with `& $c key -Combo escape`.
- **Keep the list off the prompt in a short pane.** Split a pane down three times (right-click,
  `& $c key -Combo down` six times one at a time - `Split Down` is the sixth row with no
  selection - then `enter`), clicking into the lowest pane each time; the last pane is about
  five rows tall. Focus it, press Enter a few times so the prompt sits on its bottom row, then
  `& $c key -Combo down` and `& $c shot -Name 56-short-pane-list`. The list sits above the
  prompt, holds only as many rows as fit (four here), and the prompt line with its ghost is
  still visible beneath it.
- **Confirm the import ran once.** `& $c state` shows `"ImportedPowerShellHistory": true` in
  `command-history.json` and no folder-less entries, because `launch` pointed the import at an
  empty file. A run that shows commands this run never typed has read the user's history and
  its isolation has failed.
- **Proof set.** `40-reverse-search.png` through `56-short-pane-list.png`, the `state` dump of
  `command-history.json` with `Directory` set on every entry this run recorded, and the
  re-created `marker.txt`.

## Gotchas

- History is flushed like the rest of the run's state - a command submitted seconds ago may not
  be in the JSON yet. Re-read `& $c state` after `& $c stop` for the complete file.
- The overlay takes the keystrokes while it is open. `type` goes into the search box, not the
  shell, and `Up`/`Down` move the selection rather than recalling shell history.
- The overlay builds only the rows that fit the pane, each 32px tall, however long the history
  is. `Up` past the top row, or the mouse wheel, brings older commands in; the counter at the
  right is the place to read the total, not the number of rows on screen.
- In a split tab the overlay covers only the pane that pressed `Ctrl+R`. To check it, split
  right, `& $c focus -X 900 -Y 400`, press `ctrl+r`: the search box sits under the right pane
  (client x > 600), and the left pane stays visible. Before the fix it opened over the left pane.
- `Ctrl+R` going to the shell instead of opening the overlay is correct whenever no new
  PowerShell prompt has been drawn since the last Enter - for example right after a command was
  submitted and is still running, or in a pane launched as `cmd.exe` or
  `powershell.exe -NoLogo`, which have no integration. Use `Ctrl+Shift+R` in a recipe that must
  open the overlay regardless.
- Enter in the overlay executes immediately. Never leave a destructive command in this run's
  history and then drive reverse search over it.
- `Tab` accepts the ghost suggestion before the shell ever sees it, so `Tab` does not do the
  shell's own completion while a suggestion is showing.
- While the list is open, `Up`, `Down`, `Enter`, `Tab` and `Esc` belong to it, not the shell.
  `Enter` there inserts the command; a second `Enter` (list closed) is what runs it.
- The list closes on its own when a command is submitted, a new prompt is drawn, a full-screen
  program starts, the pane loses focus, or any of `Backspace`, `Delete`, `Left`, `Home`, `End`
  or a Ctrl/Alt combination is pressed. A screenshot taken after any of those shows no list,
  which is correct.
- `Enter` means different things in the two pickers. In the suggestion list it **inserts** the
  command and leaves it unrun; in the `Ctrl+R` overlay it **runs** the command at once.
- The import runs once per config directory, not once per launch: it sets
  `ImportedPowerShellHistory` in that directory's `command-history.json` and never imports again
  there. Every `launch` makes a fresh config directory, so every run imports - from the empty
  `CENTAUR_PSREADLINE_HISTORY` file `launch` creates, never from the user's real one.
- Type a prefix one character at a time when the recipe needs its ghost. `type` sends the whole
  string in a burst, and a ghost is computed per keystroke against what the shell has echoed so
  far plus that one key - keys that arrive before the echo of the previous ones produce no
  match, and nothing recomputes it when the echo lands. A burst-typed prefix showing no ghost is
  this, not a ranking failure. One more character typed slowly brings the ghost back.
- The ghost and the list are positioned on a row pitch of `fontSize * 1.2`, not the
  `Line height` setting. At the default `1.2` they sit exactly on the text rows; at any other
  line height they drift off them, so run these recipes at the default.
- An integrated PowerShell pane records only what PowerShell itself runs (OSC 633;E). A
  command typed inside something it launches - `ssh`, `wsl`, `cmd`, a REPL - is not recorded.
- The empty-prompt ghost needs shell integration (OSC 133;B marks where the prompt ends). A
  pane without it shows nothing until the first character is typed, which is correct.
- The suggestion only appears for a genuine prefix match of a recorded command. A typo in the
  prefix means no ghost text, which is correct behaviour and not a failure.
- Only a bare `powershell`/`pwsh` shell command is integrated. A shell command with arguments
  (`powershell.exe -NoLogo`) or another shell (`cmd.exe`) runs without integration: it records
  from the submitted line, tracks `cd` off that line, and shows no empty-prompt ghost.
- An integrated pane does not record a command PSReadLine's `AddToHistoryHandler` keeps out of
  its own file. Under PSReadLine 2.2 or later the default handler does that to lines that look
  like they hold a secret (`password`, `token`, `apikey`, `secret`...), so a recipe command
  containing one of those words is never recorded or suggested - which is correct.
- Only a pane launched with the integration script takes its folder from OSC 7. In a plain
  shell (`cmd.exe`, `powershell.exe -NoLogo`) an OSC 7 sent by something running inside it -
  `wsl`, `ssh`, an editor - is ignored, and the pane keeps tracking `cd` off the submitted line.
  A Unix-style report such as `file://localhost/home/me` is ignored even in an integrated pane.
- A pane launched with integration that has not reported a folder 10 s after its first output
  shows a `Shell Integration` warning toast, once per app run. Seeing it under the default
  PowerShell means the integration script failed to load, not that the toast is wrong.
- A `command-history.json` that cannot be read is never saved over. Centaur copies it beside
  itself as `command-history.json.unreadable-<yyyyMMddHHmmss>`, starts an empty history, skips
  the PSReadLine import that launch, and shows a `History Error` toast naming the copy. If the
  copy cannot be made it saves no history that session instead.
- Multi-line commands are never recorded, imported or suggested: accepting one would send each
  line to the shell as its own Enter. A PSReadLine entry joined with backticks is skipped on
  import, which is correct.
- A `Shell history` warning toast naming a PowerShell process and PID means `Up` or `Down` took
  900 ms or more because that process, outside Centaur, holds PSReadLine's history lock. It is
  the user's own shell, not the run's: report it, never stop it. It shows once per PID per run.
- The run's history file starts empty. A recipe that assumes the user's history is present is
  testing the wrong file and its isolation has failed - check `& $c doctor`.
