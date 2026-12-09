# Install and updates

Centaur ships as a Velopack installer, `Centaur-win-Setup.exe`, attached to each GitHub release.
It installs per user into `%LocalAppData%\Centaur` with a desktop and Start menu shortcut, and
needs no administrator rights. An installed copy checks GitHub for a newer release 30 seconds
after starting and every six hours after that. It downloads the release in the background and
says so in a toast. It installs the update the next time Centaur starts with no other window
from the install open, then restarts into the new version. It never restarts a running window
itself, and it never installs while another window is open, because installing ends every
process running from the install folder.

## Sub-features

- `updates-install` runs Setup.exe, which installs and launches Centaur from the install folder.
- `updates-download` finds a newer release, downloads it, and shows `Centaur <version> is ready`.
- `updates-guard` leaves the downloaded update pending while another installed window is open.
- `updates-apply` installs the pending update on a lone start and restarts into the new version.
- `updates-offline` shows nothing when GitHub cannot be reached.
- `updates-dev` does nothing at all in a build that was not installed, including `& $c launch`.

## How to get to it (user POV)

- Download `Centaur-win-Setup.exe` from the latest release and run it.
- Leave an installed Centaur open for 30 seconds while a newer release exists.
- Close every Centaur window, then start Centaur again.

## Driving it with control-centaur.ps1

`control-centaur.ps1` launches the repo's Debug build, which is not installed, so it proves only
`updates-dev`. The rest needs real releases and a real install, done by hand in PowerShell.

Preconditions:

- `Test-Path "$env:LOCALAPPDATA\Centaur"` is `False`. If it is `True` the user has Centaur
  installed: stop, because installing and updating over it would replace their copy and close
  their windows.
- No `Centaur.App` process is running from `%LocalAppData%\Centaur`.
- `vpk` is installed at the version in `Centaur.App.csproj`
  (`dotnet tool install -g vpk --version 1.2.161`).
- `GithubSource` in `VelopackUpdater.cs` is switched to `prerelease: true` for the run, and
  switched back afterwards. Test releases must be pre-releases, or they become the release every
  real user is offered.

Steps:

- Build two versions. Run
  `dotnet publish src/Centaur.App/Centaur.App.csproj -c Release -r win-x64 --self-contained true -p:Version=<v> -o <dir>`
  for `0.0.1-velopack.1` and `0.0.1-velopack.2`.
- Release each one the way CI does. Push its tag, then run
  `gh release create v<v> --draft --prerelease` (the draft is what release-please leaves). Then
  run `vpk download github`, `vpk pack -u Centaur -v <v> -p <dir> -e Centaur.App.exe`, and
  `vpk upload github --tag v<v> --merge --publish --pre`. The release is published with
  `releases.win.json`, and the second one also carries a delta package of a few hundred KB.
- `updates-install`: set `CENTAUR_CONFIG_DIR` to a scratch folder and run the first release's
  `Centaur-win-Setup.exe`. One `Centaur.App` runs from
  `%LocalAppData%\Centaur\current\Centaur.App.exe`, and its `ProductVersion` is
  `0.0.1-velopack.1`.
- `updates-download`: wait about 40 seconds. `%LocalAppData%\Centaur\packages` gains
  `Centaur-0.0.1-velopack.2-full.nupkg`.
- `updates-guard`: start the installed exe a second time. Both PIDs stay alive on
  `0.0.1-velopack.1`, and the package stays in `packages`.
- `updates-apply`: close both windows by PID, then start the installed exe once. Within about 10
  seconds one `Centaur.App` with a window runs on `0.0.1-velopack.2`.
- Clean up. Close it by PID. Run `& "$env:LOCALAPPDATA\Centaur\Update.exe" --uninstall --silent`.
  Run `gh release delete v<v> --yes --cleanup-tag` for both releases, and revert the
  `prerelease` switch.

## Gotchas

- Never stop or uninstall by process name. The user's own Centaur may be running from the same
  install, and applying an update ends every process there anyway.
- The `ready` toast expires after a few seconds, so the package file is the durable proof of a
  download, not a screenshot taken later.
- A test release published without `--pre`, or with `prerelease: false` left in the client,
  becomes the latest stable release, and every installed copy updates to it.
- Unsigned builds make SmartScreen warn on Setup.exe. That is expected until the installer is
  code-signed.
