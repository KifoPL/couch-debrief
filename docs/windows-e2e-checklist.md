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
| Save reminder: turning it on | with the real game closed, then again with it running: "Remind me" in the coach's window; read `TAGame\Config\TAStatsAPI.ini` | only `PacketSendRate` changed; with the game running the card asks for a restart and goes after it; Settings says "On. If you forget, you hear a short sound..." once connected | 2026-12-29, app build .159, game closed: only `PacketSendRate` changed, from 0 to 1. **Not verified**: turning it on while the game runs |
| Save reminder: the sound | exclusive full screen, an online match: finish it without saving; then save. Again with the sound off in Settings, and with the volume at 10% and 100% | about 2 s after the end you hear two knocks over the game, once; "Got it." is silent; with the sound off nothing plays; `%APPDATA%\CouchDebrief\app.log` has one "reminder due" and one "reminder gone" line for each match, with no name, match id or path | 2026-12-31, online match, dev .182: **pass**, the player noticed the sound. **Not verified**: the sound off, and 10% and 100%. It takes the place of a card over the game: on 2026-12-30, in an online match in exclusive full screen, the player did not see that card. The likely cause is that exclusive full screen covers other windows; this is inferred, not proven |
| Save reminder: the band | the app's window on a second monitor, scrolled down, with a question typed: finish a match without saving, then save. Again with Narrator on | a coral band across the top of the window with John and his line, then a teal "Got it." for 1.5 s, then it goes; the scroll position and the typed question stay; Narrator reads the line | 2026-12-31, online match, dev .182: **pass**, the player noticed the band; it went after 4 s because the player left the score screen. **Not verified**: "Got it." after a save, the scroll position and typed question, Narrator. Seen with the old card, 2026-12-29, private matches: when the next match starts by itself, the game sends `MatchDestroyed` with the next match's guid, `MatchCreated` with an empty guid and `MatchInitialized` with the next guid; the first of them takes the reminder away |
| Save reminder: when the game writes the file | save from the score screen, then ask for the save during play (Backspace), and watch the `Demos` folder until you are back in the menu | the file lands when the player saves, before leaving; leaving never writes one. So every match with a result and no file gets the reminder on the score screen, whatever happened in earlier matches | 2026-12-29, private bot matches, local time. Saved from the score screen: file 56 s after `MatchEnded`, 15 s before `MatchDestroyed`. Asked for during play: the game says it "will auto-save when the game ends", but opens a "Save replay" name box on the score screen and writes the file only on OK. Box left unanswered (`MatchEnded` 23:18:06.3, the next match started by itself, `MatchDestroyed` 23:19:17.2 with the next match's guid): no file. Cancelled (`MatchEnded` 23:20:03.8, `MatchDestroyed` 23:20:41.7): no file. OK (`MatchEnded` 23:22:18.5, file 23:22:48.9, `MatchDestroyed` 23:22:51.8): file on OK. No file was ever written because of leaving. Leaving a match sends `MatchDestroyed` with that match's guid |
| Save reminder: never in the way | exclusive full screen, three times: the app's window closed to the tray, minimized, and open on a second monitor; finish a match without saving, with a controller in use | the game keeps the focus and never minimises; the window stays as you left it; `app.log` says "window in the tray", "window minimized" and "window visible" | new since this run |
| Save reminder: costs nothing | Task Manager, CPU and GPU of Couch Debrief during a match, on the score screen with the band up, and after it went; the window open on a second monitor, once in front (click it) and once not; the handle and thread count before and after the sound; the game's frame rate all along | about 0% CPU and GPU; John, the bars and the lines in the window hold still until the game closes; handles and threads are back to where they were a few seconds after the sound; no drop in frame rate | new since this run |
| Save reminder: "Hear it" | Settings: move the volume, press "Hear it" without saving, press it fast many times; then switch the sound output off or unplug it and press it again; look at the Windows volume mixer | it plays at the volume on screen, one sound at a time; the window never freezes; without an output a line under the volume says the sound didn't play; `app.log` has one "hear it" line for each press; the mixer shows it under Couch Debrief | 2026-12-31, dev .182: the first clicks were silent, later ones were heard. The cause is **open**: see "Open" below. The line and the log are new since then |
| Save reminder: quiet | leave a match early, play offline, watch a saved replay to its end (note which match events come, and in which order) | no sound and no band | 2026-12-29, with the old card: none after an offline bot match, and none after a saved replay played to its end. **Not verified**: leaving a match early |
| Save reminder: turning it off | turn it off in Settings with the game running, Save, close the game, read the ini | the old `PacketSendRate` is back, also after the game closed (note if the game writes the file again when it closes) | 2026-12-29, turned off with the game closed: the ini came back byte for byte, and the game did not rewrite it on closing. **Not verified**: turning it off while the game runs |
| Save reminder: another program | run a second program that listens on the Stats API port | both get events | 2026-12-29: the app and a second program were connected at the same time |
| Settings: sections | open Settings; change something in each of the six sections, go back through all of them, Save, open Settings again. Again with Cancel | each edit is still there in every visit and after Save; Cancel drops them all; nothing in the window fades | new since this run |
| Settings: opened for a reason | tray "Check for updates"; "Set up the coach" without an AI; "Check it in Settings" after a refused key; each also with Settings already open on another section | "App" with the answer of the check; "AI connection" for the other two, with the focus on the picked or first provider | new since this run |
| Settings: Save refused | with Rocket League running, turn the reminder on and lock `TAStatsAPI.ini` (or make it read-only), go to "Your coach", Save. Again with a Custom endpoint without `https://` | it opens the section with the cause, with the focus on the switch or the field, a dot on its row and the message next to Save | new since this run |
| Settings: keyboard and Narrator | Tab to the list, arrows, Enter, Ctrl+Tab; with Narrator on | one Tab stop for the list; Narrator reads the name, the position and "needs a look"; the section title is a heading; a refused Save is read at once; one focus ring on every control | new since this run |
| Settings: display settings | text size 150% and 225%, display scaling 150%, high contrast; make the window as small as it goes | Save is on the screen above the taskbar, nothing is cut off, the picked section is easy to see | new since this run |
| Settings: update from the last release | install over a version with every setting changed, open Settings, visit each section, Save | `settings.json` holds the same values | new since this run |
| Coaches: update from a version with tones | set the tone to Savage, pick Jane, type a coach name, install over it, open Settings and Save; again with Gentle and no name | Tm8 with your name, then Marzipan with their own name; the AI key and every other value in `settings.json` are the same | new since this run |
| Coaches: the six tiles | Settings, "Your coach": watch the tiles, move the mouse over one, pick each with the mouse and with the arrow keys, Save; again with Narrator on | the picked one celebrates, the others idle and look at the mouse; Narrator reads the name, the words and "selected"; after Save the window icon, the tray icon and the conversation show the new coach | new since this run |
| Coaches: nothing moves with the game on | Settings open on "Your coach" on a second monitor: start Rocket League; then close it and click another window; then turn Windows animations off. Watch CPU in Task Manager | all coaches stand still each time, about 0% CPU | new since this run |
| Coaches: the voices | with a real AI, save a replay with each coach, ask one question, let the session end; with "Your pronouns" not set and set | each coach sounds like themselves, in every kind of line; the pronouns are right; without them nobody guesses, only Vanessa may say "queen" | new since this run |
| Save reminder: display settings | text size 150%, then high contrast, then display scaling 150%, with the band up in the smallest window | the whole line shows and stays readable, nothing is cut off | **not verified** |
| Show me: open a goal | reminder off, a saved game, game still running: "Show me", "Set it up", "Turn it on"; close the game, start it, wait for the menu, "Show me" again, then on another goal of the same game | only `PacketSendRate` changed, and only after "Turn it on"; after the restart the game is still listed, under "Last session", until a new one is saved; the replay opens about 5 s before the goal; no save reminder at the end of the replay | new since this run |
| Show me: the game comes to the front | Rocket League in the main menu, exclusive full screen, then minimized: "Show me" in the app. Again, and switch to a third program right after the click. Then save a replay on the score screen, press "View now", let it start, and press "Show me" in the app | the game comes to the front by itself and the goal goes in on screen; the third program keeps the front, and the row says "It's open in Rocket League. Switch to the game to watch."; after "View now" the links are on and "Show me" works the same way | new since this run. Note how long the game takes to come back from minimized: the app waits 3 s (`ReplayOpener.FrontTimeout`) |
| Show me: never in a match | open the list during a match and on the score screen; then restart only the app during a match | every "Show me" is off with one line under the list, until you leave the match; after the restart the line says the app can't tell yet, until a match has ended | new since this run |
| Ask the coach | ask in English and in Polish with each AI you have; press Enter twice; ask one thing the data lacks ("who scored?"); ask a follow-up | one answer per question, in its language, in one font; he says so when he does not know; the follow-up is understood | new since this run |
| Ask the coach while the game runs | click the field on a second monitor during a match, ask, wait for the answer; watch CPU in Task Manager | nothing moves in the window: no bar, no blinking caret, no fade | new since this run |
| Save as image with Polish text | save a take with ą, ś or ż as an image | the take in Fredoka with its marks in place, the small lines in Inter | new since this run |
| The coach's line across a game start | the window open on a second monitor with a take or a summary in the bubble: start Rocket League. Again with the window closed to the tray when the game closes, start the game again, then open the window. Again minimized. Then close the game each time | the bubble, the line under it and the cards always have their text, at once; nothing fades in | new since dev .182, where the bubble was empty |
| Two views: there and back | open the window; click "Dashboard" top right, then the same spot again, a few times; the same with Tab and Space; again with Narrator on, and at text size 150% | the window opens on the coach; the same spot goes there and back; the focus stays on the button; Narrator reads "Show the dashboard" and "Back to John"; nothing is cut off | new since this run |
| Two views: the match label | save a win and a loss, on the blue and on the orange team, one of them decided in overtime | your own goals first, "Win" or "Loss", in your team's colour; "OT" only on the overtime game; the time is when the match was played | new since this run. The overtime property was checked in the parser's source only, never on a real replay |
| Two views: overtime of older games | start the new version with a history from before, Rocket League closed, and wait for the scan | games whose replay is still in `Demos` are read once more, and those decided in overtime get "OT"; the next start reads none of them again | new since this run |
| Two views: after a restart | take a few takes, a summary and two questions; quit from the tray and start again; ask a follow-up | the same conversation, with the same times; the follow-up is answered without the older questions | new since this run |
| Two views: update from the last release | install over a version with takes and history | takes, summaries, history and settings are all there | new since this run |
| Two views: another player | pick another player in Settings, Save | the questions of the player before are gone | new since this run |
| Two views: the game starts | window open on a second monitor with a summary as the newest bubble: start Rocket League. Again with the window in the tray, and minimized; then open it. Again right after you asked a question, while the bubbles still move | his new line is at the bottom at once, complete; nothing moves while the game runs | new since this run |
| Two views: the mark | open the dashboard, save a replay, wait for the take | the dashboard stays; a coral dot is on the way back, and Narrator says "something new"; it is gone after you went there | new since this run |
| Two views: the save band | finish a match without saving, once with the conversation open and once with the dashboard | the same band and the same sound over both | new since this run |
| Two views: goals against | "See the N goals against" under a take after a loss, then "Show me" | the dashboard opens at that game with its list open; "Show me" works as before, and is off in a match | new since this run |
| Two views: the focus | Tab to "Copy" under the newest take, start typing in another program, and close Rocket League; then come back to the window. Again with the goal line: Enter on it, once short and once held | the window stays behind the other program and takes no key; back in it the focus is on "Copy" beside that take. The dashboard opens with the focus on the goal, and a held Enter does not press "End goal" | new since this run |
| Two views: high contrast | turn on a contrast theme, restart the app | every match label can be read | new since this run |
| Wide window: both views | maximize the window on your widest monitor, then drag its edge slowly narrower and wider across the point where it changes, with the conversation and then the dashboard open; again at text size 150% | wide, the conversation is left and the dashboard right, each scrolls alone, nothing flickers or is cut off; narrow, the view that was open is back with its "Dashboard" button | new since this run |
| Wide window: the switch | Settings, "Appearance": turn "Chat and dashboard side by side" off, Save, with the window maximized; restart the app; turn it on again | one column at once and after the restart; both views again after the second Save | new since this run |
| Streamed answers: each AI, game closed | Rocket League closed. With each connection you have (an OpenAI key, an Anthropic key, a Gemini key, a custom endpoint such as OpenRouter or Ollama, ChatGPT sign-in, GitHub Copilot sign-in): ask a question with a long answer, in English and in Polish; save a replay for a take | the first words take the place of "is going over your games…", then the bubble grows with whole words to the end; nothing blinks, jumps or changes back; links and Copy come with the complete text. Note for each connection if it grew or came whole | new since this run |
| Streamed answers: each AI, game running | the same questions with each connection during a match, the window on a second monitor; save a replay too | the answer and the take grow in steps, at most five a second, with no bar and no push; the game keeps the focus; CPU of Couch Debrief in Task Manager stays near zero | new since this run |
| Streamed answers: OpenAI without a verified organization | an OpenAI key of an organization that is not verified, with a model that needs it to stream | every answer comes whole, without an error; the ones after the first come a little sooner | new since this run |
| Streamed answers: the game starts or the line drops | ask, and start Rocket League while the answer grows; ask again, and turn the network off while it grows; then "Try again". Close the game, and start it again while the summary grows | the words on screen stay and the answer is finished; without the network the words stay and "The rest of the answer never came." with "Try again" comes under them within 20 seconds; that clears them and starts again. The summary goes on growing | new since this run |
| Streamed answers: reading back | in a long conversation scroll up while an answer grows; then the same at the bottom; type the next question meanwhile | the place you read stays; at the bottom the newest line stays in sight; the typed text and the focus stay | new since this run |
| Streamed answers: Narrator | Narrator on: ask a question, wait; go to the bubble with the Narrator keys while it grows | the answer is read once, when it is complete; until then the bubble says that he is going over your games | new since this run |
| Copilot after an update | signed in to Copilot on 0.3.0, install the new version, start it | still signed in, the download runs by itself, the next take comes | new since this run |

## Found and fixed in this run

- A test build in a temp folder had pointed the real Run key at itself (the value named another session's scratch
  folder). Any Release copy wrote the key; now only an installed copy (Setup.exe or the portable zip) does.
  `StartupRegistrationTests`.
- The coach name box, the replay folder box and the start-with-Windows switch in Settings had no accessible name, so
  screen readers and UI Automation saw an unnamed switch. `KeyStorageTests.Every_settings_field_and_switch_has_an_accessible_name`.

- The coach's bubble was empty with Rocket League running (2026-12-31, dev .182); Windows accessibility still read its text.
  His line faded in from opacity 0. When a fade ends early, Avalonia keeps the opacity it had reached as the control's own
  value, and a fade in a hidden window waits at 0. So a game that started before the fade had ended left the bubble at 0 for
  every later line. Tests reproduce this; what held the fade up on that PC is not known. Nothing in the main window fades in
  now. `StillInGameTests`.

## Open

- "Hear it" was silent for the first clicks on 2026-12-31 (dev .182) and worked later. The cause is not known. The next time,
  read the "hear it" lines in `app.log`: "sound played" for a silent click means that Windows reported success, so
  look at the output device.

## Not a bug, but worth knowing

- "Couldn't check for updates" in a test build: the GitHub repo is private, so Velopack cannot read its releases.
