# Brief: own-baseline

**Request:** measure each saved game against your own usual game with the same result (a win against your wins, a loss against your losses), and when the game closes show a summary of the session against that baseline, with the coach's AI line on it.

- Type: feature
- Issue: #3 "Compare to your own baseline" ("keep analysed games, show each game vs your wins and your losses (wins to wins, losses to losses), plus a session summary when the game closes.")
- Branch: `feature/own-baseline`
- Base SHA: `61a8bce37419b8e1d3a715f04dfe2a388a050d59c7406124c577d4f7d45749be` (origin/main with #2 roast slider merged; was `ac7f716`)
- Chosen variant: **C, "One line"** (approved 2026-12-18, see README `## Decision (2026-12-18)`). Reference screens: `screens-chosen/`. The patch still contains A and B; implement only C (drop `Variant`, `IsA/IsB/IsC`, the A summary card, the B cards, A's per-card rows, the switcher, `ProtoMode`/`Proto*` and `Prototype/`).
- Out of scope: persistence of anything new across restarts (issue #4). Issue #2 (coach tone, `CoachTone` in Core, `JohnTint`) is merged and is the base: build on it.

## Facts a fresh implementer needs

- Games and their metrics are already kept: `GameHistory` (`src/CouchDebrief.RocketLeague/GameHistory.cs`) holds every analysed game, including the startup backfill, and already saves it to `history.json`. The baseline reads `History.Games()`; this issue adds no new game storage.
- What is new and in memory only: the coach's words (per-game take, session summary) and the session summary itself. They go through a small seam, `IDebriefStore` (see "Store for #4").
- A "session" is the games saved since Rocket League last started (`GameRunning` false → true). It ends when the game closes (`GameRunning` true → false); that is when the summary is built and the coach is asked.
- The baseline is "your usual": the average of each behaviour stat over all earlier games in history with the same result, the game itself (or the whole session, for the summary) left out. Not limited to the dashboard period.
- Behaviour stats only (same as the dashboard's wins-vs-losses rows): double commits, double commits while behind, missed shots, time on zero boost. Goals, shots and saves follow from winning and are never compared.
- A stat is "better"/"worse" when the gap is at least 15% of the bigger of the two values (`Baseline.Notable`); otherwise "about usual". The verdict names the stat furthest from usual.
- No hardcoded John lines. The verdict and captions are plain stat copy ("Worse than your usual loss: missed shots 6, you average 2."); John's lines come only from the AI (per-game take from issue #1, plus a new session summary request).

## Affected areas and files

| Area | File | Change |
|---|---|---|
| Baseline maths (new, pure) | `src/CouchDebrief.RocketLeague/Baseline.cs` | `StatVsUsual`, `GameVsUsual`, `SessionVsUsual`, `Baseline.Compare(game, history)`, `Baseline.Session(tonight, history, played)`, `Baseline.Verdict` |
| Debrief store (new) | `src/CouchDebrief.RocketLeague/DebriefStore.cs` | `GameDebrief`, `SessionDebrief` records, `IDebriefStore`, `InMemoryDebriefStore` |
| Main view model | `src/CouchDebrief.App/ViewModels/MainViewModel.cs` | `ReplayEntry.Vs` and its display props (`Verdict`, `VerdictMark`, `Rows`, `TopRows`, `UsualCaption`, `FirstOfKind`); `UsualRow` record; summary state (`Summary`, `SummaryState`, `SummaryTake`, `SummaryNote`, `SessionStart`, `EndSession`, `AskSummary`, `SetSummary`, `AskSession`, `Debriefs`); `OnGameRunningChanged` ends/starts the session; `Fill` computes `Vs`; hero props (`HeroLine`, `HeroArt`, `HeroNote`, `HeroPending`, `HeroAction`, `CanBlink`) also cover the summary in B and C |
| Main window view | `src/CouchDebrief.App/Views/MainWindow.axaml` | variant C only: the verdict chip + sentence under the hero note, the "Tonight" strip above Next game, the verdict line on session cards, verdict-chip styles, arrive animation. The hero art keeps #2's `JohnTint` MultiBinding on `HeroArt`; the summary face goes through `HeroArt`, so it is tinted by tone with no extra change |
| Main window code-behind | `src/CouchDebrief.App/Views/MainWindow.axaml.cs` | prototype only (switcher keys, `Root` motion class); production: at most the motion class |
| App wiring | `src/CouchDebrief.App/App.axaml.cs` | wire `AskSession` to the coach client like `AskCoach`; pass `Debriefs` |
| Coach client | `src/CouchDebrief.App/CoachClient.cs` | Add `AskSessionAsync` sharing the HTTP/error mapping with `AskAsync` (extract a private `SendAsync(system, user)`), passing `settings.CoachTone` like `AskAsync` does since #2; `AskAsync`'s signature unchanged. Per-game: pass the game's `GameVsUsual` to `CoachPrompt.Build` |
| Coach prompt | `src/CouchDebrief.RocketLeague/CoachPrompt.cs` | Add `BuildSession(SessionVsUsual, coachFirst, CoachTone tone)` reusing #2's persona, rules and `ToneBlock` (Gentle/Honest/Savage). Per-game (decided): add an optional `GameVsUsual? usual = null` parameter after `tone`; when present, the user JSON gets `usual_<stat>` and `usual_games` fields. Additive; #2's tone text unchanged |
| Coach tone | `src/CouchDebrief.Core/CoachTone.cs`, `src/CouchDebrief.App/JohnTint.cs` | read only (from #2) |
| Settings | `src/CouchDebrief.Core/Settings.cs`, `SettingsWindow`, `SettingsViewModel` | unchanged (`CoachTone` read only) |
| Game history | `src/CouchDebrief.RocketLeague/GameHistory.cs` | unchanged (read only) |
| Dashboard | `src/CouchDebrief.RocketLeague/Dashboard.cs` | unchanged (`PlayedAt`, `MateLeft` reused) |
| Tests | `tests/CouchDebrief.Tests/` | baseline maths tests, summary state tests, screenshot test for the chosen variant; `ScreenshotTests.Session` made `internal` (prototype only) |

Overlap with #2 (now merged into the base): `CoachPrompt.cs`, `CoachClient.cs`, `MainWindow.axaml` (all additive), `App.axaml.cs` (one line). `Settings.cs`, `CoachTone.cs`, `JohnTint.cs`: read only. The prototype patch applies cleanly on this base.

## Store for #4 (coordinator constraint)

- Game metrics already persist in `GameHistory` (`Entry(RocketLeagueMetrics Game, DateTime Written)`); the baseline needs nothing else.
- The new per-game record is `GameDebrief(string File, DateTime PlayedAt, string Result, string? Take)`; the per-session record is `SessionDebrief(DateTime Start, DateTime End, IReadOnlyList<string> Files, int Wins, int Losses, string? Summary)`. Plain records of strings, numbers, dates and lists: no UI, Avalonia or view-model types, keyed by the replay file name (stable across runs).
- Both live behind `IDebriefStore` (`Save(GameDebrief)`, `Save(SessionDebrief)`, `Game(file)`, `Sessions()`). This issue ships `InMemoryDebriefStore` only and injects it as `MainViewModel.Debriefs`. Issue #4 adds a file-backed implementation (same JSON + temp-file pattern as `GameHistory.Save`) and swaps it in `App.axaml.cs`; nothing else changes.
- Comparisons (`GameVsUsual`, `SessionVsUsual`) are derived on demand from history and never stored.

## Behaviour

1. After a saved replay is analysed, `entry.Vs = Baseline.Compare(game, History.Games())`.
2. With no earlier game of that result (first win or first loss on record): no rows; the verdict reads "Your first win on record. It sets the bar." (or loss).
3. When the game closes and the session has at least one analysed game: build `Summary` (wins tonight vs usual win, losses tonight vs usual loss, record, minutes played from the play log or summed game lengths), save a `SessionDebrief`, ask the coach (`AskSession`) unless there is no key.
4. Session summary states reuse `TakeState`: NoKey (numbers only, "Add an AI key and John sums up every session." + link), Pending ("John is going over tonight…" + bar after 180 ms), Ready, BadKey, Timeout, RateLimited, Failed ("Couldn't reach the AI." + "Try again"). Same timeout as the take (20 s).
5. No wins tonight: the wins group is replaced by "No wins tonight…" (B) or simply absent (A, C). No losses tonight: the same for losses.
6. When the game starts again, the summary clears.
7. While a summary exists and the game is closed, John's bubble speaks the summary (face: proud if more wins, unimpressed if more losses, smug if even); the note under it reads "Tonight: 1 W · 2 L in 41 min."

## Acceptance criteria (each testable)

- B1: `Baseline.Compare` on a loss uses only earlier losses (`UsualCount` = number of earlier losses) and on a win only earlier wins; the game itself is never in its own baseline.
- B2: A stat 15% or more better than usual is `Better`, 15% or more worse is `Worse`, otherwise neither; `Standout` is the one furthest from usual.
- B3: With no earlier win, a win has `FirstOfKind` and the verdict says it sets the bar (same for losses).
- B4: Setting `GameRunning` false after saving games gives a non-null `Summary` with the right W/L counts, and with a key and a fake `AskSession` the state goes Pending → Ready with `SummaryTake` equal to the reply.
- B5: No key: `AskSession` is never called and `SummaryState` is NoKey; the numbers still show.
- B6: Setting `GameRunning` true clears the summary.
- B7: Each `SessionDebrief`/`GameDebrief` saved to `IDebriefStore` contains only plain data and round-trips through `System.Text.Json` unchanged.
- B10: The session summary request uses `Settings.CoachTone` (its system prompt ends with that tone's `ToneBlock`), and John's summary face is tinted by tone through `JohnTint` like the take's.
- B11: The per-game prompt with a `GameVsUsual` contains the usual numbers and the usual game count; without one it is unchanged from #2.
- B12: When the game starts again, the summary clears and "This session" holds only games saved since then.
- B8: Variant C at 960×680, 720×680 and full height with nothing past the right edge, for every stage in the README.
- B9: Existing tests stay green.

## Decisions (2026-12-18, approved)

- Variant C: verdict chip + one sentence under John's bubble and on each session card; once the game closes, John's bubble speaks the AI session summary (face by record: proud / unimpressed / smug, tinted by tone) and one "Tonight" strip shows the result dots and the single stat that moved most.
- Baseline = all earlier history with the same result, not the dashboard period; no minimum count ("from 1 win" is fine). Stats and 15% threshold as above.
- The summary stays until Rocket League starts again; lost on restart (#4).
- "This session" resets when a new game session starts.
- No key: numbers plus the "Add an AI key" link under John's bubble.
- The per-game take prompt also gets your usual numbers (additive).
- Takes and summaries live in `IDebriefStore` (in memory); not persisted (#4).
