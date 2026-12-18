# Prototype: own-baseline (issue #3)

Each saved game is measured against your own usual game with the same result (a win against your wins, a loss against your losses), and when Rocket League closes you get a summary of the session against that baseline, with John's AI line on it.

## Run it live

```powershell
# from the repo root, on a checkout of 61a8bce (origin/main with #2 merged)
git apply docs/design-mockups/own-baseline-prototype/prototype.patch
$env:PROTO_VARIANT = "A"            # A, B or C
$env:PROTO_HISTORY = "normal"       # normal, nowins, nolosses (optional)
$env:PROTO_AI = "answers"           # answers, fails, nokey (optional)
dotnet run --project src/CouchDebrief.App
```

Fixture data only (no real replays, settings or AI calls). The switcher at the bottom right: ←/→ (or the arrow keys) switch variants; "Save a replay" adds tonight's next game (then made-up ones) with its comparison and take; "Close the game" ends the session and brings up the summary (the fake AI answers after 1.6 s); "Start the game" clears it; "AI: …" cycles answers / fails / no key; "History: …" cycles a normal history, no wins yet, no losses yet. Revert with `git apply -R docs/design-mockups/own-baseline-prototype/prototype.patch`.

Re-capture: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeOwnBaselineStages"`.

## Variants

- **A. In the session list:** each game card in "This session" gets its two stats furthest from your usual win or loss, as bar pairs (this game in Paper, your usual in teal or dusk). When the game closes, a summary card with a small John, his AI line and the same rows for tonight's wins and losses tops the list. Everything below the fold at 960×680; the hero is unchanged.
- **B. Last game card:** a card right under John shows the newest game against your usual, all four stats with bars and a verdict. When the game closes it becomes the "Tonight" card (record, result dots, wins vs usual win, losses vs usual loss) and John's bubble speaks the session summary. Above the fold, pushes the dashboard down by about 230 px.
- **C. One line:** a verdict chip and one sentence under John's bubble ("↓ Worse · Worse than your usual loss: missed shots 6, you average 2.") and on each session card. When the game closes, John's bubble speaks the summary and one "Tonight" strip shows the result dots and the single stat that moved most. Smallest footprint.

Screens (chosen variant C only, re-captured on 61a8bce with #2's tone and tint): `screens-chosen/<flow>-<nn>-<stage>-<size>.png`, sizes `960x680` (the fold), `720x680` (narrow), `960-full`, `720-full`. The A and B screens were dropped after the decision.

- `game-`: 01 loss vs usual, 02 win vs usual, 03 first game of the session, 04 no wins yet (first win on record), 05 no losses yet (first loss on record).
- `summary-` (game closed): 01 pending, 02 ready (1 W 2 L), 03 one game, 04 no wins tonight, 05 no wins yet in history, 06 no key, 07 AI failed, 08 gentle tone, 09 savage tone.

## Motion (not visible in headless shots)

- A comparison card or the summary arriving: fade + rise 8 px over 200 ms, cubic ease-out (B card, C strip, A summary card).
- Summary pending: a small coral indeterminate bar after 180 ms (the only loop). In B and C the summary line replaces John's bubble with the existing take animation (fade + rise, 200 ms); his face snaps to the session mood.
- Summary error: the error line fades in over 240 ms, no shake.

## Decision (2026-12-18)

Michał chose **variant C** ("let's go with C") at 09:34 UTC, with no tweaks, and explicitly accepted it ("accepted variant C") at 09:35 UTC, after knowing #2 had merged and C would be rebased onto it. The approval covers C ported onto #2's base (tone setting, John tint); the rebuilt screens are shown for information, not as a new gate. He was shown these defaults with the screenshots and did not change them, so they hold:

- Baseline: all earlier saved games with the same result (wins vs wins, losses vs losses), game being judged excluded. No minimum count; "from 1 win" is fine.
- Stats: double commits, double commits while behind, missed shots, time on zero boost. Better/worse at a 15% gap.
- Session: games saved from Rocket League starting until it closes. The summary stays until Rocket League starts again; lost on app restart (persistence is #4).
- John's session line is a new AI request. No key: numbers plus the "Add an AI key" link under John's bubble.
- "This session" list resets when a new game session starts (follows from the session definition above).
- Per-game take prompt also gets your usual numbers (recommended in the ask, not objected to), so John can compare to your usual loss/win. Keep the change additive.
- Ordering: Michał said to wait for #2 (roast slider) to merge first. Implement only after #2 is on `origin/main`; then rebase and re-check overlap (step 4), building on #2's CoachPrompt/tone and John tint.
- The game store stays in memory behind `IDebriefStore`, ready for #4 to swap in a file-backed version.

Fixed along the way (implementation, 2026-12-18):

- An empty verdict chip showed under John's note before any game was compared (`Latest` null): the chip now binds to `HeroVerdict`.
- A replay still being read when Rocket League closed was left out of the summary and its W/L. Now the summary shows the numbers so far, waits for the last replay being read, then rebuilds with every game and asks John once. A replay read after the next session started does not bring the old summary back.
- John's idle line with a wins-vs-losses gap said "your losses all look the same", contradicting the Next game card below it (shown whenever the AI summary failed). It is a pre-existing stat template in `CoachLine`, not an AI line, and now says one stat sets your losses apart from your wins, matching the card.
- A rate-limited summary said "Trying again in N s." with no retry behind it; it now says "The AI says too many requests." with "Try now".

## Open questions (answered in Decision above)

1. Which variant: A (detail per game, below the fold), B (a card at the top, more numbers) or C (one line per game, one strip per session)?
2. Baseline scope: all your saved games with the same result (assumed), or only the dashboard's period (7/30 days)? Should there be a minimum (for example 3 earlier wins) before comparing, or show "from 1 win" as now?
3. How long does the summary stay? Assumed: until Rocket League starts again (lost on restart until #4).
4. Should the per-game take prompt also get your usual numbers, so John can say "two more than your usual loss"? It would add fields to `CoachPrompt.Build`'s user JSON (#2 touches that file too).
5. Session = games saved since the game started (assumed). The "This session" list currently keeps every game since the app started; should it reset when a new session starts?
6. With no key, the summary shows numbers only plus "Add an AI key" (A shows the link in the card; B and C under John's bubble). Fine, or hide the link since the dashboard already has the key card?
7. Which four stats: double commits, double commits while behind, missed shots, time on zero boost (same as the wins-vs-losses rows). Add shot accuracy or last back?
8. The 15% threshold for "better"/"worse" (matches the dashboard's gap rule); OK?
