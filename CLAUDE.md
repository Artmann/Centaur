- Don't use CONSTANT_CASE. Use camelCase or PascalCase for variables and functions.
- Don't include Claude in the commits

## Formatting and Linting

- **CSharpier** for formatting: `dotnet csharpier format .`
- **Roslyn Analyzers** for linting: runs automatically during `dotnet build`
- Run `dotnet csharpier check .` to verify formatting without writing changes
- **roe** for codebase intelligence: `dotnet roe .` (dead code, duplication, health) - exits non-zero on findings and gates CI
- Suppress roe false positives in `roe.json`; prefer scoped `deadCode.ignore` over top-level `ignore`
- `roe.json` raises `health.maxTypeMembers` to 40 for `TerminalControl` (Avalonia overrides) and `VtParser` (sequence dispatch); every other health threshold stays at its default
- CSharpier is a local dotnet tool — run `dotnet tool restore` after cloning

## Commit Messages

- Don't include Claude as the author in commit messages
- Use [Conventional Commits](https://www.conventionalcommits.org/) - release-please derives the
  version bump and the changelog from them, so the prefix is load-bearing
- Format is `<type>(<optional scope>): <subject>`. Keep the existing prose subject style after the
  prefix: `feat(tabs): give the tab strip room, and a double-click to rename`
- Types in use: `feat`, `fix`, `perf`, `refactor`, `docs`, `test`, `build`, `ci`, `chore`
- `feat` bumps the minor, `fix` and `perf` bump the patch, and a `!` after the type or a
  `BREAKING CHANGE:` footer bumps the major
- A commit with no recognised prefix is skipped entirely - it neither bumps the version nor appears
  in the changelog. Nothing in CI catches this, so it is on you to get the prefix right

## Verifying the App

- The app has no scripting port. To prove GUI behaviour, drive the real window with the
  `verify-centaur` skill (`.claude/skills/verify-centaur/`) rather than reasoning from the code
- `.claude/skills/verify-centaur/features/` is the maintained map of user-facing features and how
  to drive each one. When a feature changes or a shortcut moves, update the matching feature file
  in the same commit
- Runs land in `.verify/<runId>/` (git-ignored): `artifacts/` for screenshots, `config/` for the
  instance's persisted JSON, `workdir/` for the scratch directory its shells start in

### Config isolation

- `ConfigPaths` (`Centaur.Core.Terminal`) resolves where session, settings and history JSON live.
  It is `%APPDATA%\Centaur` unless `CENTAUR_CONFIG_DIR` overrides it
- That override is what lets a verification instance run **while the user has Centaur open**
  without inheriting - and then overwriting - their tabs, history and settings
- Redirecting the `APPDATA` environment variable does not work: Windows resolves
  `SpecialFolder.ApplicationData` through `SHGetKnownFolderPath`, which reads the user's profile
  rather than the environment. Route every new state file through `ConfigPaths`, never through
  `Environment.GetFolderPath` directly
- Never stop Centaur by process name - that takes the user's own terminal with it. Signal only
  the PID the run started

## Session Persistence

- `SessionAutosave` is the policy for writing `session.json`; `SessionManager` only wires it to
  the window, the timer and `SessionStore`. Keep decisions about when to save in the policy,
  where `SessionAutosaveTests` drives them with a fake clock
- **A Windows restart kills the shells before Centaur**, and each dead shell closes its pane. A
  save that runs between those closes records a shrinking layout, which is how tabs used to be
  lost. Two things prevent it: a pane closed by its shell exiting holds saves back for
  `ShellExitGrace`, and saving freezes for good once the window closes or Windows sends
  `WM_QUERYENDSESSION` (`SessionEndWatcher`). Never add a save path that bypasses either
- Saves go through `JsonFileStore` as a flushed temp file swapped in with `File.Replace`, which
  keeps the previous version as `session.json.bak`. An unreadable `session.json` is copied aside
  and the backup restored over it; a missing one is a fresh start and the backup is left alone
- `SessionPersistenceE2ETests` drives the real exe with `cmd.exe` shells and kills them one at a
  time, **slower than the debounce**. Killed all at once, the window closes before any save runs,
  and the test passes against code that loses every tab on a real restart

## Avalonia Rendering

- Avalonia uses **immediate-mode rendering** - each frame receives a fresh canvas
- The canvas is NOT preserved between frames (starts cleared/transparent)
- Incremental/dirty-region rendering doesn't work with `ICustomDrawOperation.Render()` because unchanged areas won't be redrawn
- Always do full redraws in custom draw operations
- Timer-based update coalescing (batching multiple updates into one render) is still useful for reducing flicker from rapid PTY output
- `PaneFrameLoop` parks when nothing is dirty or animating, so an idle pane asks for no frames.
  Anything visible must go through `MarkDirty` (safe from any thread; it wakes the loop through
  the dispatcher). Something that repaints on its own clock has to keep the loop ticking, as
  blink does through `TerminalRenderer.BlinkingStarted`, or it freezes on its first frame
- Draw operations run on the compositor thread, after the UI thread may already have disposed
  what they hold. `TerminalRenderer` guards `Render` and `Dispose` with one lock and draws
  nothing once disposed; anything else a draw operation touches needs the same, or closing a
  pane mid-frame is an access violation that takes the app down

## Extension & Provider Pattern

The codebase uses an **ExtensionHost** (`Centaur.Core.Hosting`) to manage component lifecycle and extensibility.

### Extensions (activate/dispose)

- Implement `IExtension` (`ActivateAsync` + `IAsyncDisposable`)
- During activation, extensions receive an `IExtensionContext` to query providers and subscribe to events
- Subscribe to typed events via `context.Events.Subscribe<TEvent>()` — returns `IDisposable` for cleanup
- Extensions are disposed in reverse registration order
- Example: `FpsOverlayExtension` in Centaur.Rendering

### Providers

- Implement `IProvider` (with `Priority` for ordering) and a domain-specific interface (e.g., `IThemeProvider`, `IRenderOverlay`)
- Providers are passive — they supply data/capabilities, no lifecycle needed
- An extension can also be a provider (auto-registered as both)
- Query via `host.GetProvider<T>()` (highest priority) or `host.GetProviders<T>()` (all)
- Example: `CatppuccinThemeProvider` implements `IThemeProvider`

### Events

- Defined as record types in `TerminalHooks.cs` (e.g., `TerminalReadyEvent`, `ThemeChangedEvent`)
- Published via `events.Publish<T>()` (sync) or `events.PublishAsync<T>()` (async)
- Adding a new hook = adding a new record type, no enums or string keys

### Wiring

- Extensions and providers are registered in `App.ConfigureServices()` using `Microsoft.Extensions.DependencyInjection`
- `ExtensionHost` is a singleton resolved from the DI container
- `TerminalControl` resolves the host via `App.Services.GetRequiredService<ExtensionHost>()`
- `ActivateAsync` is called on attach, `DisposeAsync` on detach
- Provider interfaces that need framework types (e.g., SkiaSharp) live in the project that owns those types (e.g., `IRenderOverlay` in Centaur.Rendering), not in Core
- **A registration for a derived interface does not satisfy the base one.** `ExtensionHost` is
  built from `IEnumerable<IProvider>`, and `AddSingleton<IThemeProvider, CatppuccinThemeProvider>()`
  does not appear in it even though `IThemeProvider : IProvider`. Register the concrete type once
  and forward both interfaces to it
- **The container does not detect a cycle that runs through factory lambdas.** `ServiceProvider`
  only sees cycles through constructor-injected call sites; a cycle closed by two
  `AddSingleton(sp => ...)` factories re-enters its own cache for the same key and deadlocks
  silently — the app starts, stays alive, and never shows a window, with nothing on stderr.
  Break such a cycle with a `Func<T>` resolved on demand, not a direct dependency.
  `AppServiceGraphTests` resolves the graph on a background thread with a deadline so this fails
  a test instead of hanging a run

## Settings

- `Settings` (`Centaur.Core.Terminal`) is a flat bag of properties persisted to `settings.json`
  through `ConfigPaths`, clamped on load, raising `Changed(id)` on every write. There is no apply
  or cancel step anywhere in the settings UI
- The settings page renders from `SettingsRegistry.All`, a list of `SettingDescriptor` records.
  **Adding a setting is one property on `Settings` plus one descriptor** — never a new layout
  method. Adding a tab is one `SettingsTab` enum value. Search picks up both for free
- Search fuzzy-matches `Title`, `Keywords` and `Section` only. `FuzzyMatcher` is
  subsequence-based, so matching the prose `Description` makes almost every row match almost
  every query
- **Fluent styles controls through theme resources, not properties.** Setting `Background` or
  `Foreground` on a `TextBox`, `ComboBox`, `Slider` or `ToggleSwitch` leaves stock Fluent chrome
  bleeding through on hover and focus — `OverlayTheme.StyleTextBox` exists to stuff 21 resource
  keys onto each box. The settings page uses a hand-rolled segmented control, numeric stepper
  and switch (each a `Border` plus a `TextBlock`) rather than pay that cost three more times
- The settings page is a **page, not an overlay**: its labels use `OverlayControls.UiFont` via
  `CreateUiLabel`, because the terminal's monospace makes an application surface read as terminal
  output. Only the two boxes that hold code - the shell command and the folder path - stay mono
- `OverlayTheme.Card` and `Hairline` are blended from the background **towards the foreground**
  rather than taken from the palette, so one formula lightens the sidebar on a dark theme and
  darkens it on a light one. A section is a dim header over a `Hairline` rule, with its rows
  beneath separated by whitespace - no card, no per-row border - so **every section keeps its
  heading**, single-row ones included: the header and its rule are the only thing grouping rows
- The page owns the title bar while it is open: `MainWindow.ShowSettingsChrome` calls
  `TabBar.Suppress`, shows the `windowTitle` label and sets `Window.Title` to `Settings`. The
  strip needs a suppression flag of its own because `TabBar.Update` recomputes `IsVisible` from
  its tab count, and a pane exiting behind the page would otherwise bring the strip back
- Cells store resolved `uint` ARGB colours, not palette indices, so a theme change needs an
  explicit recolour pass over both screens and the scrollback (`TerminalSurface.SetTheme`).
  Without it, text already on screen keeps the old palette
- **Every interactive surface on the settings page is a `SettingsButton`** - never a bare `Border`
  with a `PointerPressed` handler. A `Border` is not focusable, so a hand-rolled one has no tab
  stop, no Space/Enter and no focus visual. `Border.Render` is sealed, so the focus ring is the
  button's own permanently-1px border with only its colour changing; never thicken it on focus, or
  the layout shifts by a pixel
- A theme change **rebuilds the page**, destroying the control the keyboard is on. `SettingsPage`
  reads the focused button first and restores focus by the row's `Tag` (the setting id) afterwards
- Secondary text is solved for contrast, not picked from the palette. `theme.Palette[8]` is a text
  role on Latte and a surface role on the three dark flavours, so a fixed blend fails AA on some
  palette whichever factor you choose. `OverlayTheme` scans the blend and takes the first amount
  that reaches 4.5:1
- The chrome brushes are published into `App.Resources` once and **mutated in place** afterwards.
  Avalonia brushes are observable, so every control already holding one repaints without
  reloading a dictionary

## Metrics

- Every metric is an instrument on `CentaurMetrics.Meter` (`Centaur.Core.Diagnostics`). Adding
  one is a field in `CentaurMetrics` and a `Record` where it happens; time a block with
  `using (CentaurMetrics.X.Measure()) { ... }`. Nothing else needs wiring
- Names are `centaur.<area>.<what>` and durations are milliseconds. Tags split a series, so keep
  their values to a small fixed set - the key kind, never the text typed
- `MetricsExtension` records the meter and appends a summary a minute to
  `ConfigPaths.Root()/metrics/metrics-yyyyMMdd.jsonl`, keeping 14 days. Nothing leaves the
  machine. Each line carries log-scale buckets so percentiles merge honestly across intervals
- Read them with `tools/metrics-report.ps1 [-Hours 24] [-Name centaur.input]`, or watch live
  with `dotnet-counters monitor -n Centaur --counters Centaur`
- `centaur.input.echo` is key-to-first-output per pane, tagged by key kind (`InputLatency`).
  Shells run in the OpenConsole shipped beside the app (`ConsoleHost`, from the
  `Microsoft.Windows.Console.ConPTY` package), which sends a redraw about 1 ms after the shell
  writes it. Windows' own conhost holds every redraw for its 60 Hz render tick, ~16 ms. Set
  `CENTAUR_CONPTY=inbox` to compare; a missing bundled file falls back to conhost with a toast
- conpty.dll quietly starts the system conhost when `OpenConsole.exe` is not beside it, so
  `ConsoleHost` checks both files itself rather than trusting that the DLL loaded
- A pseudo console closed while its shell is still starting leaves the shell and its host
  running for good, on either host. `PseudoConsole.Dispose` terminates the shell it started,
  and a stray one also keeps `dotnet test` from exiting, since it inherited the test host's
  output
- PSReadLine 2.0 (Windows PowerShell's) can keep the history file's mutex for good after
  finding it abandoned, and every other shell then waits a second on each Up. The integration
  prompt releases it (`__centaurFreeHistory`); `ShellIntegrationTests` cover both ways it gets
  stuck
- A PowerShell outside Centaur can hold that mutex too, and nothing Centaur sends reaches it.
  When Up or Down takes 900 ms or more, `HistoryLockAdvisor` asks `HistoryLockProbe` who owns
  every `PSReadLineHistoryFile_*` mutex in the session and toasts the first holder that is not
  one of Centaur's own shells, once per PID

## Error Handling

- **Never swallow exceptions silently** — always show a toast notification to the user
- Use `INotificationService.Show(title, message, severity)` to display errors as toast notifications
- `INotificationService` is in `Centaur.Core.Hosting` (framework-agnostic), implemented by `NotificationServiceExtension` in Centaur.App using Avalonia's `WindowNotificationManager`
- Resolve via DI: `App.Services.GetRequiredService<INotificationService>()`
- Error messages must be **actionable** — tell the user what went wrong and what they can do about it
- When planning features, always consider what errors can occur and include the exact error messages in the plan

