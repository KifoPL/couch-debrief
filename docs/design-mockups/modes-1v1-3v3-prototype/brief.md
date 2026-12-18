# Brief: modes-1v1-3v3

**Request:** support 1v1 and 3v3 next to 2v2: decide which metrics make sense per mode, show each mode on its own numbers and baseline, and keep every 2v2 result exactly as it is.

- Type: feature (with analyzer bugs found for 3v3)
- Issue: #9 "Support 3v3 and 1v1 — analysis has an allModes path but it is untested on real data; decide which metrics make sense per mode."
- Branch: `feature/modes-1v1-3v3`
- Base SHA: `9a4fc39` (origin/main; was `a4c6131`). Commits since a4c6131 (AI provider picker, website, one AI-key banner line) do not touch the analysis, dashboard or session card; the patch applies cleanly.
- Chosen variant: **B, "Mode pills"** (approved 2026-12-18, see README `## Decision (2026-12-18)`). Reference screens: `screens-chosen/`. The patch still contains A and C: implement only B (drop `Variant`, `IsA/IsB/IsC`, `ShowOtherModes`, `OtherModes`, the C "Also played" line, the A/C branches in `Refresh` and `NumbersLabel`, the switcher, `Proto*`, `Prototype/`, `PrototypeModesProbe` (turn into real asserts) and `PrototypeModes1v13v3Stages`).

## Final behaviour (B)

- More than one mode in history: "2v2 · 3v3 · 1v1" pills (only modes played, order 2v2, 3v3, 1v1) before the period pills, same segment style; label stays "Your numbers". One mode only: no pills, dashboard exactly as today.
- The dashboard opens on the newest game's mode and follows it until the player picks a pill; a pick holds until the app restarts (or that mode has no games).
- Everything below the pills (win rate, last 10 dots, per match, teammate left early, wins vs losses, Next game, John's line) is that mode only; "Played today" and the day bars count every mode. 1v1 hides "Teammate left early" and the double-commit rows.
- Session cards: headline gets " · 1v1"/" · 3v3" (2v2 unchanged), verdicts compare within the mode and name it; 1v1 card details show shots and saves.
- In 3v3 the label "% both ahead of ball" reads "% whole team ahead".

## Facts a fresh implementer needs

- "allModes" today is only a flag on `ReplaySet.Select` (`.Where(g => allModes || g.TeamSize == 2)`). The app never sets it: `GameHistory.Games()` returns 2v2 only. The analyzer runs on every mode and `GameHistory` stores every mode, so 1v1/3v3 games are analysed, cached and then hidden from the dashboard. Only a unit test with fake data ever passes `allModes: true`.
- But a 1v1/3v3 replay saved during a session still lands on a session card, gets compared to your **2v2** baseline and sent to the AI with teammate stats that read as perfect. On the user's real 2v2 history (42 games), a 1v1 game with that player's normal solo numbers gets: "Better than your usual win: double commits 0, you average 7.8." and the card says "no double commits · … · last back 0%".
- Analyzer in 3v3: every teammate rule uses only the **first** teammate found (`players.FindIndex(q => q.Team == tm && q.Name != nm)`): double commits with the second teammate are never counted, "last man" means "behind teammate #1", "both ahead" ignores teammate #2, conceded `LastBack`/`MateY` use `mates[0]`.
- Fix (in the patch): use all teammates. Last man = behind every teammate; mate distance = nearest teammate; "both ahead" = whole team ahead of the ball; double commit = you and any teammate within 600 uu; strict = you and any of those close teammates closing > 300 uu/s; conceded `LastBack` = behind every teammate, `MateY` = deepest teammate. With one teammate each rule is algebraically the 2v2 rule, and the output is byte-identical (see Proof).
- No threshold needs to scale with team size as long as every comparison stays inside one mode (rates differ by mode: more double commits in 3v3, last man ~33% vs ~50%, more touches/shots in 1v1; a per-mode baseline absorbs that). Distances (600 uu commit, 200 uu challenge) are physical and stay.

## Metric matrix

| Metric | 1v1 | 2v2 | 3v3 |
|---|---|---|---|
| Boost (avg, % zero, % full, collected/used per min) | keep | keep | keep |
| Speed, % supersonic, % air/ground, avg dist to ball | keep | keep | keep |
| % def/off third, % ahead of ball | keep | keep | keep |
| Whiffs, missed saves | keep | keep | keep |
| Shot attempts, on target, missed, accuracy, goals, saves, assists, score, touches | keep | keep | keep |
| Double commits (loose, strict, by third, by score, kickoff) | hide (no teammate) | keep | adapt: any teammate |
| % last man / last back | hide (always you) | keep | adapt: behind both teammates |
| Avg teammate distance | hide | keep | adapt: nearest teammate |
| % both ahead of ball | hide (= % ahead of ball) | keep | adapt: whole team ahead |
| Conceded goals: last back, mate Y | hide last back | keep | adapt: behind both / deepest mate |
| Teammate left early (dashboard tile, AI field) | hide | keep | keep (any teammate) |
| Lobby averages (`ReplaySet.Summarize`) | per mode | per mode | per mode |

## Affected areas and files

| Area | File | Change |
|---|---|---|
| Analyzer | `src/CouchDebrief.RocketLeague/ReplayAnalyzer.cs` | all teammates in last man, mate dist, both ahead, double/strict commits, conceded LastBack/MateY |
| Modes | `src/CouchDebrief.RocketLeague/ReplaySet.cs` | `TeammateKeys`, `ModeName`, `HasTeammates`, `Modes(games)`; `Select(..., mode:)` |
| History | `src/CouchDebrief.RocketLeague/GameHistory.cs` | `Games(int mode = 2)`, `AllGames()`; `CurrentVersion` 1 → 2 so cached 3v3 games are re-read |
| Dashboard | `src/CouchDebrief.RocketLeague/Dashboard.cs` | 1v1 drops double-commit rows; `playtimeGames` so time played counts every mode |
| Baseline | `src/CouchDebrief.RocketLeague/Baseline.cs` | compare only with same-mode games; 1v1 drops teammate stats; `GameVsUsual.Mode` ("3v3 ") in verdicts; `Session` compares tonight's main mode |
| Card copy | `src/CouchDebrief.RocketLeague/GameNotes.cs` | headline gets " · 1v1"/" · 3v3" (2v2 unchanged); 1v1 details: shots + saves, no double commits/last back |
| AI prompt | `src/CouchDebrief.RocketLeague/CoachPrompt.cs` | 1v1 omits teammate stats and `teammate_left_early`; 1v1/3v3 add `"mode"`; 2v2 prompt byte-identical |
| Coach line | `src/CouchDebrief.RocketLeague/CoachLine.cs` | unchanged in the prototype; `Fix("dc_behind")` says "second man", consider "third man" for 3v3 |
| Main VM | `src/CouchDebrief.App/ViewModels/MainViewModel.cs` | `Mode`, `ModeOptions`, `OtherModes`, `MultiMode`, `NumbersLabel`, `PickModeCommand`; `Refresh` filters by mode; `HasMateLeft` false in 1v1; `Fill`/`EndSession` use `AllGames()`. Prototype only: `Variant`, `IsA/B/C`, `ShowModePills`, `ShowOtherModes`, `Proto*` |
| Main window | `src/CouchDebrief.App/Views/MainWindow.axaml` (+ `.axaml.cs`) | header label binds `NumbersLabel`; B mode pills; C "Also played" line; prototype switcher and ←/→ |
| App wiring | `src/CouchDebrief.App/App.axaml.cs` | `Baseline.Compare(game, History.AllGames())`; prototype harness branch |
| Prototype fixture | `src/CouchDebrief.App/Prototype/ProtoModes.cs` | prototype only |
| Tests | `tests/CouchDebrief.Tests/FakeReplay.cs` (`teamSize` ctor arg), `PrototypeModesProbe.cs`, `PrototypeModes1v13v3Stages.cs` | probe becomes real asserts; stages prototype only |
| Settings | none | no new setting (defaults over options) |

## Acceptance criteria

- M1 (2v2 unchanged): on the user's real 2v2 replays, every per-player metric, conceded goal, card headline/details, verdict, per-game and session prompt, dashboard (7/30/all) and summary are byte-identical before and after. Rerun the scratch harness (README "Proof").
- M2 (3v3 analyzer, FakeReplay with 3 per team): a double commit with the second teammate counts 1 (strict 1); a player with a teammate behind them has `pct_last_man` 0 and conceded `LastBack` false; two ahead + one back gives `pct_both_ahead` 0.
- M3 (1v1): `Dashboard.Build` rows, `Baseline.Compare` stats, `GameNotes.Details` and the prompt JSON contain no double-commit, last-man, mate-distance, both-ahead or teammate-left field.
- M4: `Baseline.Compare` on a 3v3 game uses only 3v3 history; a first 1v1 win reads "Your first 1v1 win on record. It sets the bar."
- M5: a 2v2-only history renders exactly as today (no mode control, label "Your numbers").
- M6: with more than one mode, the dashboard shows mode pills (B) and one mode at a time, opening on the newest game's mode; picking a pill switches every number below it; "Played today" and the day bars count every mode.
- M7: existing tests stay green; variant B renders at 960×680, 720×680 and full height with nothing clipped.

## Assumptions

- Hoops, Rumble, Dropshot etc. are not separated (TeamSize 2 games stay "2v2" as today).
- Session summary: W/L counts every game tonight; the stat comparison uses tonight's most played mode.
- No 1v1/3v3 replays existed on this PC; validation used 10 public ranked replays (below).

## Validation on real 1v1/3v3 replays (2026-12-18)

5 ranked 1v1 and 5 ranked 3v3 replays (platinum+, public, from ballchasing.com; kept in the session scratchpad, not in the repo), every player analysed as "you" (10 player-games in 1v1, 30 in 3v3), base `a4c6131` vs the patch:

- 1v1: base and patch identical. Teammate stats all 0 (hidden by the patch). Solo stats plausible: 2-7 min, 27-147 touches, 0-6 whiffs (about 3.3 a game with ~100 touches), defensive third 33-55%.
- 3v3, base is wrong: "last man" summed per team to 140-152% (it must be about 100%), and "last back" on conceded goals summed to more goals than were conceded (8d030ae2: 7 of 4 and 6 of 3; 30c1bebe: 3 of 2).
- 3v3, patch: last man per team sums to 96-101.5% (the rest is respawn/demo gaps), exactly one last-back player per conceded goal in all 10 team-games, "whole team ahead" is the same for all three teammates (as it must be).
- 3v3 per player-game averages, base -> patch: double commits 5.5 -> 9.9 (in def/mid/off thirds 2.8/1.1/1.6 -> 4.4/2.2/3.3), strict 3.4 -> 6.1, last man ~49% -> ~33%, whole team ahead ~10.5% -> ~5.9%, nearest teammate ~3,700 -> ~2,750 uu. Example 8d030ae2, Ionize: dc 11 -> 19, strict 8 -> 11, last man 44.7 -> 29.4%, last back 4 -> 2 of 4 goals.
- Unchanged and plausible in both: whiffs 1.5/game (your 2v2: 1.44), touches ~30/game, thirds, shots.
- dc_kickoff is 0 in all 30 3v3 player-games (your 2v2: 0.16/game). Plausible (in 3v3 one player goes, the others take boost or cheat at ~1,000 uu), not changed by the patch; worth a look if 3v3 kickoff commits matter.
- No new bug found; the patch was not changed. 2v2 re-confirmed byte-identical with the patch as saved (rebuilt from `prototype.patch` on a clean copy of `a4c6131`).
- Label to adapt when implementing: `ReplaySet.Keys` "% both ahead of ball" should read "% whole team ahead" in 3v3.
