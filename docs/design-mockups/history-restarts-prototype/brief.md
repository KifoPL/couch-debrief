# Brief: history-restarts

**Request:** keep the last session (its games, John's takes and the session summary) across app restarts, and count a match saved twice only once, as rl_analyze.py does.

- Type: feature with two bugs found on the way (mid-session restart splits the session; a duplicate save counts twice)
- Issue: #4 "Keep game history across restarts" ("store analysed games locally (cache keyed by file) so the session list and baseline survive restarts; skip duplicate saves of the same match like the Python script.")
- Branch: `feature/history-restarts`
- Base SHA: `a4c6131` (origin/main with #3 own-baseline, #6 player picker and whiff tuning merged). Started on `8d3d3a5`, rebased onto `b1b4baa`, `0912c16`, then `a4c6131`; the prototype was ported onto the player picker's `MainViewModel`/`App.axaml.cs`/`GameHistory` (see "Player picker" below).
- Chosen variant: **B, "Back on the couch"** (approved 2026-12-18, see README `## Decision (2026-12-18)`). Reference screens: `screens-chosen/`. The patch still contains A and the variant switch; implement only B: after a restore John's bubble is his usual line and the summary is a quote in the strip. Drop `Variant`, `IsB`, `ProtoMode`, `NextVariant`, `ProtoKey`, the `_proto` branch and `Prototype/`; keep `Restored` (B needs it).

## What a restart loses today (reproduced, `repro.patch`, screens `screens/00-bug/`)

| Thing | Survives? | Why |
|---|---|---|
| Analysed games, dashboard, baseline (wins vs wins, losses vs losses) | yes | `GameHistory` → `history.json` (keyed by replay file name, parse once) |
| Play time | yes | `PlayLog` → `playtime.json` |
| "This session" list (cards, verdicts) | **no** | `MainViewModel.Replays` is in memory |
| John's take per game | **no** | `InMemoryDebriefStore` (App.axaml.cs `shortcut:` line) |
| Session summary: Tonight strip, John's summary in the bubble | **no** | same |
| Session when the app restarts **while Rocket League runs** | **split** | `StartSession` sets `SessionStart = Clock()`; the summary at close only has the games saved after the restart (repro: 3 games played, summary says 1) |

Duplicate save (same match saved again, e.g. from match history, under another file name): `GameHistory.Games()` → `ReplaySet.Select` already drops it, so dashboard and baseline are right. But the live session does not: the copy gets its own card, its own AI take request, and is counted again in the session summary's W/L (repro: 1 W 1 L played, summary says 1 W 2 L, 3 AI calls). Python rule (rl-coach `rl_analyze.py` main()): same player set + same score + length within 30 s → keep the copy written first, print "duplicate of X: skipping Y". The Python cache key is `name:size`; ours is name only (unchanged here).

## Behaviour (both variants)

1. New `FileDebriefStore` (`debriefs.json` next to `history.json`; `{Version:1, PlayerId, Games: {file: GameDebrief}, Sessions: [SessionDebrief]}`), same JSON + temp-file + move write as `GameHistory.Save`, written on every `Save`. Loaded for `Settings.PlayerId`; a file for another player starts fresh (same rule as `GameHistory.Load`). Swapped in at the `shortcut:` line in `App.axaml.cs`. `InMemoryDebriefStore` stays for tests.
2. Launch with the game closed: `MainViewModel.Restore()` brings back the last stored session: its games (from `History.Games()`, only files still there), each with its stored take (state Ready) and verdict (`Baseline.Compare` against games played up to it), and the summary (`Baseline.Session` against games before the session; played time from the play log session around its end, else the games' lengths). Summary take: stored → Ready; none and no key → NoKey; none with a key → None (numbers only, no automatic AI call).
3. It stays until Rocket League starts again (the #3 rule), then a new session starts as today.
4. Time words follow the session's start date: "Tonight" (today), "Last night" (yesterday), else the weekday ("Monday"). Used in the strip title ("Last night", "Last night's game"), the hero note ("Last night: 1 W · 2 L in 41 min."), the strip sentence ("Missed shots in last night's losses: …") and the list header: "This session" while running or today, otherwise "Last night's session" / "Monday's session".
5. Launch with the game already running: the session starts at the Rocket League process's start time (`MainViewModel.GameStartedAt`, App reads `Process.StartTime` of `RocketLeague`), and the games played since then are put back on the list with their takes. Close builds the summary over all of them.
6. Duplicate save: after analysis, `GameHistory.EarlierCopy(game)` (uses the extracted `ReplaySet.SameMatch`, the exact Select rule) finds the earlier copy. The card becomes one quiet line: title "Saved twice", details "Same match as your 20:07 loss. Counted once." (weekday prefix if the copy is from another day), ghost card style (transparent, seam border, muted text). `Game` stays null, so no take, no verdict, not in the summary, not in the "N replays this session" count, and John's bubble stays on the previous game. The copy is still added to `history.json` (as today) so it is not re-read; `Games()` already drops it.

## Chosen: B, "Back on the couch"

After a restart (`Restored`) John's bubble goes back to his usual dashboard line (`HeroSession` false, no verdict chip under it); the Tonight strip carries his stored summary as a quoted muted line under the stat sentence (`StripTake`, only when the summary is Ready); cards below. In the same run (no restart) behaviour is #3's: the summary speaks from John's bubble until Rocket League starts again. `Restored` clears on a new session, on a saved replay and on a player pick.

## Player picker (#6, now on main)

- Picking another player in Settings must clear the debrief store too: `IDebriefStore.SetPlayer(playerId)` (new; same rule as `GameHistory.SetPlayer`: words for another player are dropped, the file's `PlayerId` moves to the new one and is written). Call it right after every `History.SetPlayer`: in `App.AnalyzeAsync` (first detection), `App.BackfillAsync` (after `history.SetPlayer(id)`) and in `ShowSettings`' `Saved` handler (`newPlayer`).
- `MainViewModel.OnPlayerChanged` sets `Restored = false`; restored entries have no `Path`, so the re-read drops them and the summary goes with them (tested: `Player_pick_clears_the_debriefs`).
- `GameHistory.Add` now refuses games read for another player; the duplicate branch runs after a successful `Add` and the `_generation` check.

## Affected files

| Area | File | Change |
|---|---|---|
| Debrief store | `src/CouchDebrief.RocketLeague/DebriefStore.cs` | add `FileDebriefStore` (`Load(playerId, path)`, `DefaultPath`); `IDebriefStore.SetPlayer` on both stores |
| Duplicate rule | `src/CouchDebrief.RocketLeague/ReplaySet.cs` | extract `SameMatch(a, b)` from `Select` (behaviour unchanged) |
| Game history | `src/CouchDebrief.RocketLeague/GameHistory.cs` | add `EarlierCopy(game)`; file format and `CurrentVersion` unchanged |
| Main view model | `src/CouchDebrief.App/ViewModels/MainViewModel.cs` | `ReplayEntry.Duplicate`; `Restored`, `Restore()`, `Fill(games)`, `GameStartedAt`, `When`, `SessionHeader`; `StartSession` resumes; `Fill(entry…)` duplicate branch (after `History.Add` and the `_generation` check); `Add` clears `Restored`; `OnPlayerChanged` clears `Restored`; `Status` counts non-duplicates; time words in `SummaryTitle`/`SummaryLine`/`HeroNote`; `StripTake`, `HasStripTake`; `HeroSession`/`HeroVerdict` false while `Restored` |
| Main window | `src/CouchDebrief.App/Views/MainWindow.axaml` | list header binds `SessionHeader`; `Border.cushion.dupe` style + `Classes.dupe`; `StripTake` line in the Tonight strip |
| App wiring | `src/CouchDebrief.App/App.axaml.cs` | `Debriefs = FileDebriefStore.Load(settings.PlayerId)`, `GameStartedAt`, `_vm.Restore()` after `Refresh()`; `_vm.Debriefs.SetPlayer(…)` next to each of the three `History.SetPlayer` calls |
| Prototype only | `src/CouchDebrief.App/Prototype/HistoryRestartsHarness.cs`, `MainWindow.axaml.cs` (`ProtoKey`), `Variant`/`IsB`/`ProtoMode`/`NextVariant` in the VM, `tests/.../PrototypeHistoryRestartsStages.cs` (+ `ScreenshotTests.OpenWindow/Dispatch` wrappers) | drop on implementation |
| Tests (implementation) | `tests/CouchDebrief.Tests/` | store round-trip/player tests, restore/resume/duplicate VM tests, screenshot test for the chosen variant |
| Read only | `Baseline.cs`, `Dashboard.cs`, `PlayLog.cs`, `Settings.cs`, `CoachClient.cs`, `CoachPrompt.cs` | unchanged |

User files: **no rewrite or migration** of `history.json`, `playtime.json` or `settings.json`. One **new** file, `debriefs.json`, in the same folder. Nothing to approve on that front, but Michał should know a new file appears.

## Overlap with parallel branches

- Player picker (#6) and whiff tuning: merged into the base; ported (see above). Whiff tuning did not bump `GameHistory.CurrentVersion`, so cached games stay.
- `feature/animate-john` (uncommitted in its worktree, based on an older main): `MainViewModel.cs` (ReplayEntry and AskTake/SetTake area), `MainWindow.axaml`, `MainWindow.axaml.cs`, `App.axaml.cs` → conflicts likely in all four; mostly adjacent, not the same lines.
- `feature/landing-page`: no shared files.

## Acceptance criteria

- H1: `FileDebriefStore` round-trips a `GameDebrief` and a `SessionDebrief` through a new instance on the same path; a file saved for player X loads empty for player Y; a corrupt file loads empty without throwing.
- H2: After play → close → new `MainViewModel` on the same files with the game closed + `Restore()`: `Replays` has the same games newest first, with takes (Ready) and verdicts; `HasSummary`, `SummaryTake` equal to the stored one, `SummaryRecord` with the played minutes from the play log.
- H3: `When`/`SessionHeader`: same day "Tonight"/"This session"; next day "Last night"/"Last night's session"; 3 days later the weekday.
- H4: Restored session with no stored summary: NoKey without a key, None with one; `AskSession` not called on launch.
- H5: `GameRunning` true after a restore clears it (`Restored` false, `Replays` empty, no summary).
- H6: Launch with `GameRunning` true and `GameStartedAt` 41 min ago: earlier games of the session are on the list with their takes; closing gives a summary over all of them.
- H7: Saving the same match again (other file, same players/score, length within 30 s): the new entry is `Duplicate`, `AskCoach` not called for it, `Latest` stays on the previous game, summary W/L counts it once, `Status` counts it once.
- H10: Picking another player clears `debriefs.json`'s games and sessions (the file then belongs to the new player) and drops a restored session from the screen.
- H8: Variant B renders at 960×680, 720×680 and full height with nothing past the right edge for every stage in the README.
- H9: Existing tests stay green (incl. PythonParity, which pins `Select` behaviour).

## Assumptions

- "Session list survives" = the last session only (not a browsable history of sessions). Older sessions stay in `debriefs.json` for later use.
- Takes for games of earlier sessions are stored but not shown anywhere yet.
- The time words use the session start's calendar date (a session started at 00:30 is "Tonight" at 09:00 that day).
