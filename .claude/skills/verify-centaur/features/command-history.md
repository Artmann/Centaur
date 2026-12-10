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
- `hist-prompt` shows this folder's most-used command as ghost text at an empty prompt, as soon
  as an integrated shell finishes drawing it. Only commands run in this folder or a parent of it
  qualify; a folder with no history gets no ghost.
- `hist-pane` keeps each pane's ghost its own: two split panes in different folders each show
  their own suggestion, and typing in one never moves the other's.
- `hist-accept` completes the line on `Tab`.
- `hist-list` opens a list of up to 8 alternative commands under the prompt on `Down` while a
  ghost is showing (above the prompt when there is no room below). `Up`/`Down` move the
  highlight and the ghost follows it; `Enter` or `Tab` puts the highlighted command on the line
  without running it; `Esc` closes the list. Typing refilters it. With no ghost, `Down` reaches
  the shell unchanged.
- `hist-search` opens the reverse-search overlay on `Ctrl+R` and filters it by query.
- `hist-run` runs the selected entry on Enter and closes the overlay.

## How to get to it (user POV)

- Start typing a command that was run before, and press `Tab` to accept the ghost completion.
- With a ghost showing, press `Down` to pick a different past command from a short list, then
  `Enter` or `Tab` to put it on the line.
- Press `Ctrl+R` in a pane, type to filter, move with `Up`/`Down`, press Enter to run or `Esc`
  to dismiss.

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
- **Accept a ghost suggestion.** Type a prefix of a past command: `& $c type -Text "'centaur"`,
  then `& $c shot -Name 45-ghost`. The remainder of the past command is drawn dimmed after the
  caret. Run `& $c key -Combo tab` and `& $c shot -Name 46-ghost-accepted`; the dimmed text
  becomes real input on the line.
- **Pick an alternative from the list.** Needs two recorded commands sharing a prefix: run
  `'centaur-one' | Set-Content one.txt` and `'centaur-two' | Set-Content two.txt` in
  `<run>/workdir`. Type `& $c type -Text "'centaur"`, then `& $c key -Combo down` and
  `& $c shot -Name 48-suggestion-list`. A bordered list sits on the rows under the prompt, its
  commands lined up under the typed `'centaur`, the first row highlighted with a blue bar on its
  left, and the ghost after the caret matches that row. `& $c key -Combo down` then
  `& $c shot -Name 49-list-moved`: the highlight is on the second row and the ghost changed
  with it. `& $c key -Combo enter` then `& $c shot -Name 50-list-accepted`: the list is gone,
  the chosen command is on the line in full, and it has **not** run (no new prompt below it).
  Clear the line with `& $c key -Combo escape` before moving on.
- **Close it without picking.** Type a prefix again, `& $c key -Combo down`, then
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
- **Proof set.** `40-reverse-search.png` through `51-list-closed.png`, the `state` dump of
  `command-history.json`, and the re-created `<run>/workdir/marker.txt`.

## Gotchas

- History is flushed like the rest of the run's state - a command submitted seconds ago may not
  be in the JSON yet. Re-read `& $c state` after `& $c stop` for the complete file.
- The overlay takes the keystrokes while it is open. `type` goes into the search box, not the
  shell, and `Up`/`Down` move the selection rather than recalling shell history.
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
- The empty-prompt ghost needs shell integration (OSC 133;B marks where the prompt ends). A
  pane without it shows nothing until the first character is typed, which is correct.
- The suggestion only appears for a genuine prefix match of a recorded command. A typo in the
  prefix means no ghost text, which is correct behaviour and not a failure.
- A pane launched with integration that has not reported a folder 10 s after its first output
  shows a `Shell Integration` warning toast, once per app run. Seeing it under the default
  PowerShell means the integration script failed to load, not that the toast is wrong.
- The run's history file starts empty. A recipe that assumes the user's history is present is
  testing the wrong file and its isolation has failed - check `& $c doctor`.
