# Windows end-to-end checklist

Run this on a real Windows PC before a release (issue 5). It checks the parts that unit tests can only fake: the tray,
start with Windows, key storage, the bundled rrrocket, Rocket League detection and a real replay.

Last run: 2026-12-20 on Windows 11 Pro (build 26300), from develop at `c845f4e` plus the fixes in this branch. Every item
passed after the fixes, except two that a person has to do by hand (marked below).

## Before you start

- Back up `%APPDATA%\CouchDebrief` (settings, history, debriefs, play time) and the `CouchDebrief` value under
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`reg export`). Put both back at the end.
- See whether Couch Debrief is already running (`Get-Process CouchDebrief`). Copies from 0.1.0-alpha.2 on hold a
  single-instance lock, so a test build started next to one only brings the running copy's window up and exits. In that
  case quit it from its tray menu first. Older copies (alpha.1) do not hold the lock.
- Do not start a stand-in `RocketLeague.exe` while a Couch Debrief you want to keep is running: it would log a fake play
  session and start a new session view there.

## Build it the way users get it

```powershell
dotnet tool restore
dotnet cake --target=Package --app-version=0.1.0-e2e
Expand-Archive artifacts\releases\CouchDebrief-win-Portable.zip $env:TEMP\cd-e2e
```

The portable zip counts as installed for Velopack (it has `Update.exe` and `.portable`), so it behaves like a Setup.exe
install, including the Run key. A loose `dotnet publish` folder does not, on purpose.

## Items

| Item | How | Expected | 2026-12-20 |
| --- | --- | --- | --- |
| Tests | `dotnet cake --target=Test` | 0 failed | pass: 408 passed, 0 failed, 6 skipped (replay parity and live AI tests need `RL_REPLAY_DIR` or keys) |
| Package | `--target=Package` | Setup.exe, Portable.zip; zip holds `Couch Debrief.exe`, `current\CouchDebrief.exe`, `current\tools\rrrocket.exe` | pass |
| Starts tray-first | `current\CouchDebrief.exe --minimized`; list the process's windows (`Get-Process` `MainWindowHandle`) | runs, no visible window | pass: `MainWindowHandle 0`, only hidden Avalonia message windows |
| Tray icon and its menu | look in the taskbar overflow; right-click: Open, Settings, Quit | icon present, each item works | **by hand**: the icon sits in the hidden-icons overflow and the tray menu needs the real mouse |
| Second start shows the window | start the exe again without arguments | second copy exits 0, the first shows its window | pass |
| Close hides to tray | close the main window | process keeps running | pass |
| Run key on start | after the first start, `reg query HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v CouchDebrief` | `"<path>\current\CouchDebrief.exe" --minimized` | pass |
| Run key off/on | Settings, switch "Start with Windows, in the tray" off, Save, query; on, Save, query | value gone; value back | pass |
| Run key left alone by loose builds | start a `dotnet publish` folder or a Debug run | value unchanged | pass after the fix (see below) |
| Key stored with DPAPI | Settings, paste a fake key such as `sk-test-not-real`, Save; read `settings.json` | `AiKeyProtected` is base64 of a DPAPI blob (`01000000D08C9DDF...`), no plain text | `KeyStorageTests` pass; existing key in settings is a DPAPI blob; **typing the key in the real window is by hand** (the password box refuses automation) |
| Key after restart | restart the app, open Settings | "A key is saved, encrypted for your Windows account." | partly: the line shows for the saved key; it checks the field is set, not that it decrypts, so the decrypt after a reload is covered by `KeyStorageTests` |
| Bundled rrrocket | open Settings (it reads the 15 newest replays) and watch `Get-CimInstance Win32_Process -Filter "Name='rrrocket.exe'"` | parent is the app, path is `current\tools\rrrocket.exe`, even with another rrrocket on `PATH` | pass |
| Rocket League detection | copy a harmless exe (`ping.exe`) to a stand-in name, run `GameWatcher` on that name with a scratch replay folder | `GameRunningChanged(True)` within a poll, `ReplaySaved` for a replay copied in, `GameRunningChanged(False)` the moment it exits | pass with a stand-in name (`RocketLeagueE2E.exe`); the app's name is `RocketLeague` (`RocketLeague.Definition()`); the real name was not used because two Couch Debrief copies of the user were running |
| A real replay | copy one or two replays from `Documents\My Games\Rocket League\TAGame\Demos` to a scratch folder; find the player, analyze, build the coach prompt | player found, metrics, prompt | pass: 2 replays (2v2 loss 1-4, 2v2 win 4-3), same results as the app's history |
| AI coach | a live call | a take | not run: needs a real key |
| Copilot download | on a PC without `%LOCALAPPDATA%\CouchDebrief\copilot-runtime`: Settings, GitHub Copilot, Download, sign in, save a replay | progress, "Installed v…", the code, then a take | new since this run: needs a real Copilot plan |
| Copilot after an update | signed in to Copilot on 0.3.0, install the new version, start it | still signed in, the download runs by itself, the next take comes | new since this run |

## Found and fixed in this run

- A test build in a temp folder had pointed the real Run key at itself (the value named another session's scratch
  folder). Any Release copy wrote the key; now only an installed copy (Setup.exe or the portable zip) does.
  `StartupRegistrationTests`.
- The coach name box, the replay folder box and the start-with-Windows switch in Settings had no accessible name, so
  screen readers and UI Automation saw an unnamed switch. `KeyStorageTests.Every_settings_field_and_switch_has_an_accessible_name`.

## Not a bug, but worth knowing

- "Couldn't check for updates" in a test build: the GitHub repo is private, so Velopack cannot read its releases.
