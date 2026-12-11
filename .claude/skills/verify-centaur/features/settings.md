# Settings

A full-window settings page that covers the terminal area. While it is open the **tab strip is
hidden** and the title bar says `Settings` instead - the tabs belong to the terminal underneath and
say nothing about what is on screen - while the three caption buttons stay live. A full-height
sidebar holds a search box and the **General** / **Appearance** tabs; the page beside it is a
heading over a centred column of sections, each a dim label with a hairline under it and its rows
beneath. The way out is an `✕` in the page's own top-right corner. Every edit saves and applies
immediately - there is no apply or cancel step. Closing the page returns focus to the pane that had
it.

Every affordance on the page is keyboard-operable: `Tab` walks the sidebar, the rows, the steppers
and the `✕`, arrows move within a segmented control or a radio group, `Space` and `Enter` activate,
and whatever the keyboard is standing on wears a visible ring. Nothing on the page needs a mouse.

## Sub-features

- `settings-open` opens the page with `Ctrl+,` and closes it with `Ctrl+,`, `Escape`, or the
  page's `✕`.
- `settings-chrome` hides the tab strip and names the window `Settings` while the page is open,
  and puts both back when it closes.
- `settings-nav` switches between General and Appearance from the sidebar.
- `settings-search` filters rows across *both* tabs from one query, and offers the section names
  as a way on when nothing matches.
- `settings-theme` switches the palette and repaints the panes and the window chrome live.
- `settings-font` changes font size and line height, and the grid re-measures.
- `settings-start-dir` chooses where a new pane opens: last used, home, or a specific folder.
- `settings-persist` writes every edit to `settings.json` and restores it after a restart.
- `settings-keyboard` reaches and operates every setting without a pointer, and keeps focus
  inside the page across the rebuild a theme change causes.

## How to get to it (user POV)

- Press `Ctrl+,` to open the page, and `Escape`, `Ctrl+,` again, or the `✕` in the page's
  top-right corner to close it.
- Click **General** or **Appearance** in the left sidebar.
- Type in the sidebar's search box to filter; clear it to go back to the selected tab.
- Click a segment of a segmented control (theme, bell, cursor style) to choose that value.
- Click the switch on a row that is on or off (cursor blink).
- Click a radio row to choose a starting directory.
- Click `−` or `+` on a stepper, or click into its number and type one (scrollback, size, line
  height, opacity, padding). Each carries its unit - `10,000 lines`, `14 pt`, `1.20×`, `100%`,
  `8 px` - and greys out the step that would do nothing at a bound.
- Type into the Shell box or the specific-folder box; it saves as you type.

From the keyboard alone, `Tab` from the search box walks: the sidebar tabs, then the rows in the
order they are drawn, then the page's `✕`, and only then the window's caption buttons.

- The two sidebar tabs are **one** stop, landing on the open one; `Up`/`Down` (or `Left`/`Right`)
  move between them.
- A segmented control, a radio group and the theme picker are each **one** tab stop:
  `Left`/`Right` (or `Up`/`Down`) change the choice, `Home`/`End` jump to the first or last.
- `Space` or `Enter` flips a switch or activates the `✕`.
- On a stepper, `Up`/`Down` step by one, `PageUp`/`PageDown` by ten, `Enter` commits a typed
  value and `Escape` reverts it.

## Driving it with control-centaur.ps1

Preconditions:

- `& $c doctor` reports `healthy: True` and `configInUse: True`.
- The window is at its launch size of 1200x800. Every coordinate below is a client coordinate at
  that size and moves if the window is resized.

- **Open the page.** Run `& $c key -Combo ctrl+t` for a second tab, then
  `& $c key -Combo ctrl+comma`, wait ~1s, then `& $c shot -Name 01-settings-general`. The page
  fills the terminal area, **both tab labels and the `+` button are gone**, `Settings` sits
  centred in the title bar at `~531,18`, and the minimise/maximise/close caption buttons are
  still there. The sidebar holds the search box at `~107,76` and the tabs `General` `~107,120`
  (highlighted) and `Appearance` `~107,154`. The content column is centred in the space beside
  the sidebar - `~339` to `~1060` - with the page heading `General` at `~375,81` and the page's
  own `✕` at `~1165,66`.
- **Read the General tab.** The dim `Shell` label at `~352,121`, ruled by a hairline across the
  column at `y~133`, heads the `Command` row (box at `~699,213`) and the `Starting directory`
  radios at `~356,314` (last used), `~356,368` (home) and `~356,422` (specific) - each on its
  option's name line, not centred between the name and its description - with the chosen one
  carrying a filled dot; the specific-folder box follows at `~716,477`. The `Terminal` label
  at `~362,536` heads the scrollback stepper (`−` at `~943,587`, value at `~994,587`, `+` at
  `~1045,587`) and the bell segments `Off` `~930,647`, `Sound` `~978,647`, `Flash` `~1029,647`.
- **Search across both tabs.** Click the search box (`& $c click -X 107 -Y 76`), wait ~400ms,
  run `& $c type -Text "cursor"` then `& $c shot -Name 02-search-filtered`. The heading changes
  to `Search results`, the rows collapse to one section headed `Appearance · Cursor` at
  `~385,121` holding both `Blink` (switch `~1040,171`) and `Style` (`Block` `~914,232`) even
  though General is still the selected tab, and the sidebar highlight clears. Clear the box with
  `& $c key -Combo ctrl+a` then `& $c key -Combo backspace` to return to the tab's own rows.
- **See the empty state.** With the box focused, `& $c type -Text "zzzz"` then
  `& $c shot -Name 03-search-empty`. `No settings match "zzzz".` is followed by
  `The page covers:` and one chip per section - `Shell` `~365,186`, `Terminal` `~431,186`,
  `Theme` `~503,186`, `Text` `~563,186`, `Cursor` `~623,186`, `Window` `~694,186` - each of which
  runs that section as a fresh query.
- **Switch tabs.** Run `& $c click -X 107 -Y 154` then `& $c shot -Name 04-settings-appearance`.
  `Theme` carries its own section heading at `~357,121` even though it holds one row - the
  heading and its rule are the only thing grouping rows, so every section names itself. Its
  segments carry a colour swatch each, a rounded square rather than a radio-like circle: `Latte` `~772,172`, `Frappé` `~845,172`, `Macchiato`
  `~931,172`, `Mocha` `~1019,172`. Then `Text` `~350,236` (`Size` stepper `−`/value/`+` at
  `~962`/`~1004`/`~1045,287`, `Line height` at the same columns on `,347`), `Cursor` `~357,411`
  (`Block` `~914,462`, `Underline` `~978,462`, `Bar` `~1036,462`, blink switch `~1040,521`) and
  `Window` `~361,586` (`Opacity` on `,637`, `Padding` on `,697`).
- **Flip a switch.** Run `& $c click -X 1040 -Y 521`. The track fills with the accent and the knob
  moves to the right, and `settings.json` gains `"CursorBlink": true`.
- **Type a number and watch it clamp.** Double-click the size value (`& $c click -X 1004 -Y 287
  -Count 2`), then `& $c key -Combo ctrl+a`, `& $c type -Text "99"`, `& $c key -Combo enter`,
  then `& $c shot -Name 05-stepper-clamped`. The field reads `48 pt`, the `+` glyph greys out
  because 48 is the ceiling, the `−` stays lit, and `settings.json` holds `"FontSize": 48`.
- **Switch the theme live.** Run `& $c click -X 772 -Y 172`, wait ~1s, then
  `& $c shot -Name 06-theme-latte-live`. The page, the sidebar, the section rules, the segments,
  the `Settings` title and the caption buttons all repaint to the light palette in the same
  frame.
- **Drive the whole page from the keyboard.** With the page freshly opened on Appearance:
  `& $c click -X 107 -Y 76` (search box), `& $c key -Combo tab -Count 2` (sidebar, then the theme
  picker), `& $c key -Combo home`, `& $c shot -Name 07-theme-latte-keyboard`,
  `& $c key -Combo right`, `& $c shot -Name 08-theme-frappe-keyboard`. `Home` selects Latte and
  repaints the page light; `Right` moves to Frappé and repaints it dark **with the ring still on
  the picker**. A ring on a caption button in that second shot is the focus-restore regression,
  not a pass.
- **Close it from the keyboard.** With the page open and filtered to `cursor`, run
  `& $c click -X 107 -Y 76`, `& $c key -Combo tab -Count 4` - sidebar, `Blink`, `Style`, then the
  `✕`, which takes the ring - and `& $c key -Combo space`. The page closes.
- **Check the wide layout.** Double-click the title bar (`& $c click -X 400 -Y 18 -Count 2`) and
  `& $c shot -Name 09-maximised`. The content column stays capped at 720px and stays centred in
  the space beside the sidebar rather than stretching to the window's width.
- **Prove the panes repainted too.** Run `& $c key -Combo escape` then
  `& $c shot -Name 10-back-to-terminal`. Text that was already on screen under the old theme is
  now drawn in the new one, at the new size - the recolour pass covers the existing cells, not
  just new output - and the tab strip and both tab labels are back with the title bar no longer
  saying `Settings`.
- **Prove the pane took focus back.** Run
  `& $c type -Text "Set-Content marker.txt pane-alive-after-settings"` and
  `& $c key -Combo enter`, wait ~2s. `<run>/workdir/marker.txt` holds that line. Repeat it after
  closing with the `✕` (`& $c click -X 1165 -Y 66`) rather than `Escape`: the click path has to
  hand the keyboard back too.
- **Prove window opacity composites.** With the page open, click the opacity `−` six times
  (`& $c click -X 962 -Y 637`), press `Escape`, then run
  `& $c shot -Name 12-opacity-70-screen -Screen`. Whatever sits behind Centaur shows through the
  pane background while the terminal's own glyphs stay fully opaque. A plain `shot` cannot show
  this - see the gotchas.
- **Prove persistence.** Run `& $c state` mid-run and again after `& $c stop`. Both dumps show
  `settings.json` carrying the edits, e.g. `"ThemeId": "catppuccin-frappe"`, `"FontSize": 48`
  and `"CursorBlink": true`.
- **Proof set.** `01-settings-general.png` through `12-opacity-70-screen.png`, the contents of
  `<run>/workdir/marker.txt`, and the post-`stop` `state` dump.

## Gotchas

- **A click or a keystroke in the first few hundred milliseconds after `Ctrl+,` is lost.** The
  page moves focus to the search box on a posted dispatcher callback, which lands *after* an
  immediate click and re-selects the box, swallowing what was typed. Wait ~400ms after opening
  before driving anything, and re-shoot if a `type` appears to have done nothing.
- **A theme change rebuilds the page under the keyboard.** The page reads which control was
  focused before the rebuild and puts focus back on the same setting afterwards, and only
  re-rings it if the keyboard - not the pointer - was what put it there. A shot after a keyboard
  theme change must show the ring on the picker; if it is on a caption button, the restore broke.
- **A theme change repaints the panes behind the page, not just the page.** A screenshot of the
  page alone does not prove the switch worked; the proof needs a second shot after `Escape`
  showing pre-existing terminal text in the new palette.
- **The page swallows `Ctrl+W` and `Ctrl+T` while it is open**, so a stray shortcut cannot close
  a pane behind it. Only `Ctrl+,` and `Escape` reach the window. Close the page before driving
  any tab or pane shortcut.
- **`settings.json` is written on every edit**, so `& $c state` mid-run is meaningful here -
  unlike `session.json`, which is debounced (and held for a few seconds after a shell exits).
- **`shot` cannot photograph window opacity.** `PrintWindow` renders the window into its own
  bitmap with nothing behind it, so a translucent window comes back looking flat grey. Use
  `shot -Screen`, which grabs the real screen and shows what actually composites.
- **Every section names itself, single-row ones included.** `Theme` on Appearance repeats its one
  row's title in the heading above it. That is the design - the heading and its hairline are what
  group rows now - not a duplicated label.
- **A segmented control is one tab stop, not one per segment.** `Tab` past a theme picker lands
  on the next *row*; the arrows are what move between Latte and Mocha. Driving it by pressing
  `Tab` four times walks off the row entirely.
- **`Tab` past the `✕` leaves the page.** The next stop after it is the window's minimise button,
  which takes a ring of its own. A ring on a caption button means the count was one too many, not
  that the page lost focus.
- **The `✕` under the pointer looks focused.** It fills on hover, and a `shot` taken with the
  pointer still parked on it from an earlier `click` shows that fill. Move the pointer before
  reading a shot for a focus ring.
- The page is in the shell's UI font, not the terminal's monospace. Two boxes stay monospace on
  purpose - the Shell command and the specific-folder path - because they hold code, not prose.
  A screenshot showing those two in a different face from their labels is correct.
- **The strip is hidden for two different reasons.** A single tab hides it on its own (see
  `tabs.md`) and an open settings page hides it however many tabs there are. Open a second tab
  *before* opening the page, or "the strip is gone" proves nothing.
- The nav highlight clears while a search is active, because the results are no longer one tab's.
  That is deliberate, not a lost selection.
- Every coordinate here is tied to the 1200x800 launch size. Re-screenshot after any resize
  rather than reusing them.
