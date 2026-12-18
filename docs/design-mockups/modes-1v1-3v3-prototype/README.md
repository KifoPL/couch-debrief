# Prototype: modes-1v1-3v3 (issue #9)

Support 1v1 and 3v3 next to 2v2: each mode gets its own numbers and baseline, teammate stats disappear in 1v1, 3v3 counts both teammates, and 2v2 stays exactly as it is.

## Run it live

```powershell
# from the repo root, on 9a4fc39
git apply docs/design-mockups/modes-1v1-3v3-prototype/prototype.patch
$env:PROTO_VARIANT = "A"        # A, B or C
$env:PROTO_MODES = "all"        # all (2v2 + 3v3 + 1v1), only2v2, only1v1 (optional)
dotnet run --project src/CouchDebrief.App
```

Fixture games and a fake coach only (no real replays, settings or AI calls). The switcher at the bottom right: ←/→ (or the arrow keys) switch variants; "Save 2v2 / 3v3 / 1v1" adds a game of that mode to the session. Revert with `git apply -R docs/design-mockups/modes-1v1-3v3-prototype/prototype.patch`.

Re-capture: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeModes1v13v3Stages"`. Analyzer probe (prints 1v1/3v3 numbers): `--filter "FullyQualifiedName~PrototypeModesProbe" --logger "console;verbosity=detailed"`.

## Variants

All three share the analysis and card changes (brief.md); they differ only in how the dashboard picks its mode.

- **A. Follows your last game:** no control. The dashboard, John's line and Next game show the mode of your newest game; the label says "Your 3v3 numbers" once you play more than one mode. Fewest controls; a first 1v1 game flips the dashboard to a one-game 1v1 view.
- **B. Mode pills:** "2v2 · 3v3 · 1v1" pills before the period pills, only the modes you have, hidden for one-mode players. Starts on the newest game's mode.
- **C. Home mode + "Also played":** the dashboard stays on your most played mode ("Your 2v2 numbers"); one line under the header, "Also played 3v3 · 5 W · 5 L  1v1 · 3 W · 4 L", each a link that swaps the numbers to it.

Screens (chosen variant B only, re-captured on 9a4fc39): `screens-chosen/<flow>-<nn>-<stage>-<size>.png`, sizes `960x680`, `720x680`, `960-full`. The A and C screens were dropped after the decision.

- `dash-01-mixed-newest-3v3`: 2v2 + 3v3 + 1v1 history, a 3v3 loss just saved.
- `dash-02-1v1`: 1v1 shown (A: after saving a 1v1 game; B, C: picked). No double-commit rows, no Teammate left tile.
- `dash-03-3v3`: 3v3 shown.
- `dash-04-only-2v2-unchanged`: a 2v2-only player: identical to today.
- `session-01-first-1v1`: first 1v1 game after only 2v2: "Your first 1v1 win on record", card without double commits.
- `session-02-mixed-night-closed`: 3v3, 1v1, 3v3 tonight, game closed: Tonight strip.

## Motion

No new motion. B's pills switch like the period pills (instant); C's link swap and A's follow are an instant re-render, like a period change.

## Proof that 2v2 is unchanged

Scratch harness (not in the repo) analysed the 44 real 2v2 replays in the Demos folder with base `a4c6131` and with the patch: 172 player rows, 6,880 numbers and 102 conceded goals byte-identical (SHA-256 541af948…); card headlines/details, verdicts, per-game and session prompts, dashboards for 7/30/all days and `ReplaySet.Summarize` identical too (the only diff is the new, empty `GameVsUsual.Mode` property in the debug dump).

## Open questions

1. Which variant: A, B or C?
2. No 1v1 or 3v3 replays exist on this PC, so the 1v1/3v3 numbers are validated on synthetic replays only. Save a few of each (or allow public replays from ballchasing.com) before implementing.
3. Session summary across modes: assumed W/L counts every game, stats compare tonight's most played mode.
4. Hoops/Rumble/Dropshot stay mixed into "2v2" as today.

## Decision (2026-12-18)

- **Variant B, approved by the user as-is** ("B approved"): "2v2 · 3v3 · 1v1" mode pills next to the period pills, shown only for modes the player has played (no pills when only one mode exists, so a 2v2-only player sees exactly today's dashboard). Opens on the newest game's mode.
- Teammate rules count every teammate (double commits with any teammate, last man = behind all teammates, whole team ahead, nearest teammate distance, teammate left early = any). With one teammate this is exactly the old 2v2 rule; 2v2 output must stay byte-for-byte identical on the user's 44 real replays.
- 1v1 hides all teammate metrics (double commits, last man/last back, teammate distance, both ahead, teammate left early) on the dashboard, session card, verdicts and the AI prompt.
- Each game is compared only with games of the same mode; verdicts name the mode ("your usual 3v3 loss"). No thresholds scale with team size. "Played today" counts every mode.
- In 3v3 the label "% both ahead of ball" reads "% whole team ahead".
- History cache version 1 → 2 so cached games are re-analysed.
- Validated on 5 real public 1v1 and 5 real 3v3 ranked replays from ballchasing.com (user approved the download); see brief.md.
- Base rebased to origin/main 9a4fc39. Commits since a4c6131 (AI provider picker, website, one copy line in the AI-key banner) do not touch the dashboard, analysis or session card: ignored.

### Fixed along the way

- **Flaky headless screenshot test** (`ScreenshotTests.No_verdict_chip_before_a_game_is_compared`, "The calling thread cannot access this object because a different thread owns it", about 1 run in 25 on main). Svg.Skia's `Svg` control parses a new `Source` on a pool thread and then calls `Dispatcher.UIThread.InvokeAsync`, sometimes after its test has ended (`Dashboard_john_follows_the_tone` swaps John's SVG many times). With a fresh Avalonia app per test there is no UI dispatcher between tests, so that call made the pool thread the UI thread, and the next test's render loop failed its thread check. Fix: the headless session shares one app and dispatcher across the test assembly (`AvaloniaTestIsolationLevel.PerAssembly`), so late calls queue on the session thread. Regression test: `ScreenshotTests.A_late_background_ui_call_between_tests_lands_on_the_session_dispatcher` (failed before the fix); 30 consecutive full-suite runs with no failure after it.
- **Stale README screenshot** `docs/screenshots/settings.png`: still showed the Settings window from before the AI provider picker. Re-rendered with the screenshot pipeline.
- **John's time lines ignored other modes.** `MainViewModel.Refresh` built his play sessions from the shown mode only, so after a 1v1 tonight the 2v2 pill could say "9 days off" next to a non-zero Played today. Days off, long sessions and fresh sessions now count every mode. Regression test: `ModesTests.A_1v1_played_today_means_no_days_off_on_the_2v2_pill` (failed before the fix).
- **The few-games line didn't say which mode** (coordinator ruling). With more than one mode on record it now reads "Only one 1v1 game in. Save a few more and I'll start judging your 1v1 properly."; a 2v2-only player hears the old line word for word. Test: `ModesTests.With_few_games_in_a_mode_John_names_it_but_a_2v2_only_player_hears_todays_line`.
