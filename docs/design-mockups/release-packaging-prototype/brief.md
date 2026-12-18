# Brief: release-packaging

**Request:** ship Couch Debrief as a per-user Velopack installer plus a portable zip, versioned from git tags and published to GitHub Releases, with an in-app "Update and restart" offer that checks GitHub Releases on start.

- Type: feature
- Issue: #11 "Release packaging" ("zip or installer, versioning, GitHub Releases, later code signing and auto-update.")
- Branch: `feature/release-packaging`
- Base SHA: `37622a682882cde93e14a60b488b53fee5d48fcc0c996bf1112b2350aa445a76` (origin/main; was `9a4fc39`, only the landing-page animation changed since). The prototype patch applies cleanly on it.
- Chosen variant: **C, "John says it"**, with plain copy (approved 2026-12-18, see README `## Decision (2026-12-18)`). Reference screens: `screens-chosen/` (`update-<nn>-<stage>-<960x680|720x680>.png`, `settings-<nn>-<stage>-600-full.png`). The patch still contains A and B: implement only C (drop `Variant`, `IsA/IsB/IsC`, `ShowUpdateBar`, `ShowUpdatePill`, `UpdatePill*`, `Later`/`UpdateLater`, the A bar, the B pill, the switcher, the arrow-key handler, `ProtoMode`/`Proto*` and `Prototype/`; `DownloadsAlone` is always false).
- Out of scope: code signing (a later issue). SmartScreen keeps warning until then.

## Fixed decisions (from the user)

1. Installer: **Velopack**. A per-user `Setup.exe` (no admin; Start menu shortcut and an Apps & features uninstall entry), and a portable zip next to it.
2. Versioning: pushing a git tag `vX.Y.Z` makes CI build that exact version and publish a normal (non-pre) GitHub Release holding the Setup.exe, the portable zip and the Velopack release files. Pushes to `main` keep the rolling `dev` pre-release, packed on a separate Velopack channel `dev`, so dev builds never reach stable users.
3. Auto-update ships in this PR: on start the app checks GitHub Releases and offers "Update and restart". The repo is private until launch, so the check fails (GitHub answers 404 to an anonymous request); that failure must be silent on the dashboard and never crash or nag.
4. No code signing.

## Variant C (approved)

- While John's bubble is free (no take within its 45 minutes, no session summary), an update found on start takes it: `JohnUpdates` is true for Available, Downloading, Ready, and Failed when the user's download failed (not a failed check). A take or the summary always wins; the offer comes back after.
- Lines (fixed, plain, no jokes): Available "Update's out. Version 0.4.0." / Downloading "Downloading the update." / Ready "Update's ready. Version 0.4.0." / Failed download "The update didn't download.".
- Note under the bubble: Available "You're on 0.3.2."; otherwise `UpdateLine` ("Downloading 0.4.0… 42%", "Version 0.4.0 is ready.", "The download of 0.4.0 stopped."). Link: "Update and restart" (Available, Ready) or "Try again" (failed download).
- One click on "Update and restart" downloads (determinate coral bar in the note, `UpdateProgress` 0–100) and then calls `ApplyUpdatesAndRestart` without a second click.
- Face: smug when found or ready, watching while downloading, shocked when the download failed; tinted by tone through `JohnTint` like every hero face.
- Shown even while Rocket League runs. No "Later" in C.
- Settings Version section as prototyped (same in every variant); no "Check now" link.

## Velopack facts (checked 2026-12-18)

- Library: NuGet `Velopack` 1.2.161 (latest stable, 2026-09-29; 1.2.158 is deprecated). CLI: dotnet tool `vpk`, same version.
- `VelopackApp.Build().Run()` must be the first line of `Main`, before Avalonia: Velopack starts the exe with hook arguments during install, update and uninstall, and `Run()` exits the process for those.
- `UpdateManager(new GithubSource(repoUrl, accessToken: null, prerelease: <dev channel>))`. Leave the channel unset: an app reads the channel it was packed with (`releases.{channel}.json`). Members used: `IsInstalled`, `CurrentVersion`, `CheckForUpdatesAsync()` (null when up to date), `DownloadUpdatesAsync(info, Action<int> progress, ct)` (0–100), `ApplyUpdatesAndRestart(info.TargetFullRelease)`.
- Running from `bin/` or the old Cake zip is not installed: `IsInstalled` is false and update calls throw `NotInstalledException`. The app then shows no update UI at all, only the version.
- Default Windows channel is `win`; dev builds use `--channel dev`. CI: `vpk pack --packId CouchDebrief --packVersion <ver> --packDir <publish dir> --mainExe CouchDebrief.exe --icon <ico> [--channel dev]`, then `vpk upload github --repoUrl … --token $GITHUB_TOKEN --publish --releaseName … --tag v<ver>` (`--pre` for dev). Optional `vpk download github` first, for delta packages.
- `vpk pack` also produces `CouchDebrief-win-Portable.zip` (a portable copy that can self-update; `IsPortable`).

## Affected areas and files

| Area | File | Change |
|---|---|---|
| CI | `.github/workflows/ci.yml` | Trigger on `push: tags: ['v*']` too. Tag: version = tag without `v`, pack on channel `win`, upload as a normal release named `Couch Debrief X.Y.Z` with the tag. `main`: version `<next>-dev.<yyyymmdd>.<run>` (semver2, increasing), pack `--channel dev`, replace the `dev` pre-release (keep the delete + create, now with Velopack files). PRs: build and test only. `permissions: contents: write` stays. |
| Build script | `build.cake` | `Package` keeps publishing self-contained win-x64 + `tools\rrrocket.exe`, then runs `vpk pack` on that folder (new `--channel` argument, default `win`). The old `Zip(...)` goes: Velopack's Portable.zip replaces it (decided). |
| Tools | `.config/dotnet-tools.json` | Add `vpk` 1.2.161. |
| App project | `src/CouchDebrief.App/CouchDebrief.App.csproj` | `PackageReference Velopack 1.2.161`. |
| Entry point | `src/CouchDebrief.App/Program.cs` | `VelopackApp.Build().Run()` first in `Main` (optionally `OnBeforeUninstallFastCallback` to remove the Run key, see Startup). |
| Updater (new) | `src/CouchDebrief.App/Updater.cs` | Thin wrapper over `UpdateManager` + `GithubSource`: `Check(ct) → string? version`, `Download(progress, ct)`, `ApplyAndRestart()`, `Version` (from `CurrentVersion`, else the assembly's informational version), `IsInstalled`. Every exception from the check is caught by the view model. |
| App wiring | `src/CouchDebrief.App/App.axaml.cs` | Give `MainViewModel` `CheckUpdate`, `DownloadUpdate`, `ApplyUpdate`, `AppVersion`; call `CheckForUpdate` once after start (also when started `--minimized`); pass the main view model to `SettingsViewModel` for the Version section. |
| Main view model | `src/CouchDebrief.App/ViewModels/MainViewModel.cs` (+ `MainViewModel.Update.cs` from the patch) | `UpdateStage` (None, Checking, Available, Downloading, Ready, Failed), `NewVersion`, `UpdateProgress`, `CheckFailed`, `UpdateLine`, `UpdateAction`, `RunUpdateCommand`, `CheckForUpdate`. Keep only the chosen variant's display props; drop `Variant`, `IsA/IsB/IsC`, `ProtoMode`, `Proto*`. Variant C also touches `HeroLine`, `HeroArt`, `HeroNote`, `HeroPending`, `HeroAction`, `RunHeroAction`, `NotifyHero`. |
| Main window | `src/CouchDebrief.App/Views/MainWindow.axaml`, `.axaml.cs` | C only: the hero already binds `HeroLine`/`HeroNote`/`HeroAction`; the pending `ProgressBar` becomes determinate while downloading (`IsIndeterminate="{Binding !JohnUpdates}"`, `Value=UpdateProgress`). No `Root` grid, bar, pill, switcher or arrow keys. |
| Settings | `src/CouchDebrief.App/Views/SettingsWindow.axaml`, `ViewModels/SettingsViewModel*.cs` | New "Version" section at the bottom: `Couch Debrief 0.3.2`, the update line, one link action, a progress bar while checking/downloading. Same in every variant. |
| Startup | `src/CouchDebrief.App/StartupRegistration.cs` | Installed: the Run key must point at Velopack's stable `%LocalAppData%\CouchDebrief\current\CouchDebrief.exe` (it is `Environment.ProcessPath` when installed; re-apply on start so an update keeps it right). Uninstall should delete the Run key. |
| Docs | `README.md` ("Download"), `site/index.html` (download link, line ~91 points at `releases/tag/dev`) | Setup.exe as the main download, portable zip second, dev builds as a pre-release; link to `releases/latest` once a stable tag exists. |
| Tests | `tests/CouchDebrief.Tests/` | Update stage tests (view model), screenshot test for the chosen variant and the Settings Version section. |

Read only: `Settings.cs` (settings live in `%AppData%\CouchDebrief`, outside Velopack's install folder, so updates keep them), `Rrrocket.cs` (`tools\rrrocket.exe` next to the exe, so it must be in the pack dir).

## Behaviour

1. Start: `CheckForUpdate` runs once in the background. Not installed (dev run, old zip) → no check, `Update = None`, Settings shows the version only.
2. Check throws (private repo 404, offline, rate limit) → `Update = Failed`, `CheckFailed = true`: nothing on the dashboard in any variant; Settings says "Couldn't check for updates. Trying again next start." No retry loop.
3. Nothing newer → `None`; Settings says "Up to date."
4. Newer found → `Available`; nothing downloads until the click.
5. Downloading → `Downloading` with 0–100 progress.
6. Downloaded → `Ready`; the action is "Update and restart", which calls `ApplyUpdatesAndRestart`.
7. A download the user started fails → `Failed`, `CheckFailed = false`: "The download of 0.4.0 stopped." + "Try again".

## Acceptance criteria

- R1: Pushing tag `v0.4.0` produces a non-pre GitHub Release `v0.4.0` with `CouchDebrief-win-Setup.exe`, the portable zip, `releases.win.json` and the full `.nupkg`; the exe reports `0.4.0`.
- R2: A push to `main` replaces the `dev` pre-release with `releases.dev.json` and dev-named assets; nothing is written to `releases.win.json`, so a stable install never sees it.
- R3: Running `Setup.exe` installs per-user without admin, adds a Start menu shortcut and an Apps & features entry; uninstall removes them and the Run key.
- R4: `CheckForUpdate` with a check that throws ends in `Failed` + `CheckFailed`, with no dashboard UI (`JohnUpdates` false, bubble shows the usual line) and no exception escaping.
- R5: With a fake source returning a newer version, one `RunHeroAction` goes Available → Downloading → Ready → `ApplyUpdate` called once; with a take on screen `JohnUpdates` is false and the bubble shows the take.
- R6: Settings shows `Couch Debrief <version>` and the update line for every stage.
- R7: Chosen variant renders at 960×680 and 720×680 for every stage with nothing past the right edge.
- R8: Existing tests stay green; the PR build stays "build and test" only.

## Assumptions

- Package id `CouchDebrief`; install folder `%LocalAppData%\CouchDebrief`.
- Dev versions are (decided) `<next patch of the last tag>-dev.<yyyymmdd>.<run>` (`0.1.0-dev…` until the first tag) so they always increase within the dev channel.
- Dev channel packs without deltas (decided) (the rolling release only holds the newest build).
- The repo URL is passed to `GithubSource` as a constant; no token is ever embedded in the app.
