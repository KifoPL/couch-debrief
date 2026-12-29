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
| Save reminder: turning it on | with the real game closed, then again with it running: "Remind me" on the dashboard; read `TAGame\Config\TAStatsAPI.ini` | only `PacketSendRate` changed; with the game running the card asks for a restart and goes after it; Settings says "On. John speaks up..." once connected | 2026-12-29, app build .159, game closed: only `PacketSendRate` changed, from 0 to 1. **Not verified**: turning it on while the game runs |
| Save reminder: after a match | finish an online match without saving, then save; repeat in full screen, borderless and with the game on the second screen | the card shows about 2 s after the end, bottom right of the game's screen, says "Got it." and goes. If full screen hides it, the feature needs another signal, for example a sound | 2026-12-29, private matches, full screen at 5120x2160: the card stayed up when the next match started by itself, because the game then sends `MatchDestroyed` with the next match's guid, `MatchCreated` with an empty guid and `MatchInitialized` with the next guid; fixed, the first event now takes it away (checked again in the game the same day, build .170, private bot matches, one run: the card was hidden 0.22 s after `MatchDestroyed`). **Not verified**: that a person sees it in exclusive full screen; borderless; second screen. The card also came up while the game's "Save replay" name box was open |
| Save reminder: when the game writes the file | save from the score screen, then ask for the save during play (Backspace), and watch the `Demos` folder until you are back in the menu | the file lands when the player saves, before leaving; leaving never writes one. So every match with a result and no file gets the card on the score screen, whatever happened in earlier matches | 2026-12-29, private bot matches, local time. Saved from the score screen: file 56 s after `MatchEnded`, 15 s before `MatchDestroyed`. Asked for during play: the game says it "will auto-save when the game ends", but opens a "Save replay" name box on the score screen and writes the file only on OK. Box left unanswered (`MatchEnded` 23:18:06.3, the next match started by itself, `MatchDestroyed` 23:19:17.2 with the next match's guid): no file. Cancelled (`MatchEnded` 23:20:03.8, `MatchDestroyed` 23:20:41.7): no file. OK (`MatchEnded` 23:22:18.5, file 23:22:48.9, `MatchDestroyed` 23:22:51.8): file on OK. No file was ever written because of leaving. Leaving a match sends `MatchDestroyed` with that match's guid |
| Save reminder: never in the way | with the card up: click on it, move the mouse over it, press controller buttons, look at the score screen under it | the game keeps the focus, gets every click and press (the window is layered and transparent to the mouse) and never minimises; the card covers nothing important | 2026-12-29, full screen at 5120x2160: the card covered the game's chat and friends icons (the lowest 8% of the screen); fixed, it now sits above the lowest 9% (checked again in the game the same day, build .170: the card is at y 1856 to 1974, the icons at about y 2040, so it covers nothing). A click on the card reached the game, and the game kept the focus. **Not verified**: controller; other resolutions |
| Save reminder: costs nothing | Task Manager, CPU and GPU of Couch Debrief during a match, with the card up and after it went; the game's frame rate with the card up | about 0% in all three, no drop in frame rate | 2026-12-29, full screen at 5120x2160: processor time 0.02 to 0.03 s in each 22 to 28 s wait during a match, and 0.55 s over about a minute with the card up. **Not verified**: GPU and frame rate, not measured |
| Save reminder: quiet | leave a match early, play offline, watch a saved replay to its end (note which match events come, and in which order) | no card | 2026-12-29: no card after an offline bot match, and none after a saved replay played to its end. **Not verified**: leaving a match early |
| Save reminder: turning it off | turn it off in Settings with the game running, Save, close the game, read the ini | the old `PacketSendRate` is back, also after the game closed (note if the game writes the file again when it closes) | 2026-12-29, turned off with the game closed: the ini came back byte for byte, and the game did not rewrite it on closing. **Not verified**: turning it off while the game runs |
| Save reminder: another program | run a second program that listens on the Stats API port | both get events | 2026-12-29: the app and a second program were connected at the same time |
| Save reminder: display settings | text size 150%, then high contrast, display scaling 150%, animations off | the rounded corners are transparent (no black or white corner); at text size 150% the whole card is 1.5 times as big and its corner stays 32 px from the side and 9% of the screen's height (at least 64 px) from the bottom; the whole line shows and stays readable, nothing moves with animations off | **not verified**, transparent corners included |
| Show me: open a goal | reminder off, a saved game, game still running: "Show me", "Set it up", "Turn it on"; close the game, start it, wait for the menu, "Show me" again, then on another goal of the same game | only `PacketSendRate` changed, and only after "Turn it on"; after the restart the game is still listed, under "Last session", until a new one is saved; the replay opens about 5 s before the goal; no save reminder at the end of the replay | new since this run |
| Show me: the game comes to the front | Rocket League in the main menu, exclusive full screen, then borderless, then minimized: "Show me" in the app. Again, and switch to a third program right after the click. Then save a replay on the score screen, press "View now", let it start, and press "Show me" in the app | the game comes to the front by itself and the goal goes in on screen; the third program keeps the front, and the row says "It's open in Rocket League. Switch to the game to watch."; after "View now" the links are on and "Show me" works the same way | new since this run. Note how long the game takes to come back from minimized: the app waits 3 s (`ReplayOpener.FrontTimeout`) |
| Show me: never in a match | open the list during a match and on the score screen; then restart only the app during a match | every "Show me" is off with one line under the list, until you leave the match; after the restart the line says the app can't tell yet, until a match has ended | new since this run |
| Ask the coach | ask in English and in Polish with each AI you have; press Enter twice; ask one thing the data lacks ("who scored?"); ask a follow-up | one answer per question, in its language, in one font; he says so when he does not know; the follow-up is understood | new since this run |
| Ask the coach while the game runs | click the field on a second monitor during a match, ask, wait for the answer; watch CPU in Task Manager | nothing moves in the window: no bar, no blinking caret, no fade | new since this run |
| Save as image with Polish text | save a take with ą, ś or ż as an image | the take in Fredoka with its marks in place, the small lines in Inter | new since this run |
| Copilot after an update | signed in to Copilot on 0.3.0, install the new version, start it | still signed in, the download runs by itself, the next take comes | new since this run |

## Found and fixed in this run

- A test build in a temp folder had pointed the real Run key at itself (the value named another session's scratch
  folder). Any Release copy wrote the key; now only an installed copy (Setup.exe or the portable zip) does.
  `StartupRegistrationTests`.
- The coach name box, the replay folder box and the start-with-Windows switch in Settings had no accessible name, so
  screen readers and UI Automation saw an unnamed switch. `KeyStorageTests.Every_settings_field_and_switch_has_an_accessible_name`.

## Not a bug, but worth knowing

- "Couldn't check for updates" in a test build: the GitHub repo is private, so Velopack cannot read its releases.
