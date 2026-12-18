# Prototype: history-restarts (issue #4)

Keep the last session (games, John's takes, the session summary) across app restarts, and count a match saved twice only once. Details for implementers: [brief.md](brief.md).

## What's broken today (`screens/00-bug/`)

- Restart: games, dashboard and baseline survive (`history.json`); the session list, takes and summary do not. [before quit](screens/00-bug/restart-01-before-quit-960-full.png) → [after restart](screens/00-bug/restart-02-after-restart-960x680.png)
- Restart while Rocket League runs: the summary only covers games after the restart (test only, nothing visual).
- Duplicate save: the copy gets a card, an AI call and counts again in the summary. [saved twice](screens/00-bug/duplicate-01-saved-twice-960-full.png), [summary 1 W · 2 L for 2 games](screens/00-bug/duplicate-02-summary-960-full.png)

Repro tests: `git apply docs/design-mockups/history-restarts-prototype/repro.patch` on the base (without the prototype), then `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~ScreenshotTests.Repro_"`.

## Variants

Only the hero after a restart differs; everything else is shared.

- **A, "As you left it"**: John's bubble still speaks the session summary, strip under it, cards below. (Screens removed after the decision.)
- **B, "Back on the couch"** (chosen): John's bubble goes back to his usual line; his summary moves into the strip as a quote. [same night](screens-chosen/restart-01-same-night-960x680.png), [next morning](screens-chosen/restart-02-next-morning-960-full.png), [days later](screens-chosen/restart-03-days-later-960x680.png)

Other stages (B): [game starts again](screens-chosen/restart-04-game-starts-again-960x680.png), [no key that night](screens-chosen/restart-05-no-key-960x680.png), [summary had failed](screens-chosen/restart-06-summary-had-failed-960x680.png), mid-session restart [before](screens-chosen/resume-01-two-games-960-full.png) / [after](screens-chosen/resume-02-after-restart-960-full.png) / [closed](screens-chosen/resume-03-closed-960-full.png), duplicate [saved twice](screens-chosen/duplicate-01-saved-twice-960-full.png) / [closed](screens-chosen/duplicate-02-closed-960-full.png).

Every stage at 960×680, 720×680, 960-full and 720-full.

## Motion

- Restored session: no animation on launch (it is the state you left); the Tonight strip's existing arrive (fade + 8 px rise, 200 ms) still plays when the game closes.
- Duplicate card: the card changes from "Reading the replay…" to the ghost style in place, no motion.

## Run it

```powershell
git apply docs/design-mockups/history-restarts-prototype/prototype.patch
$env:APPDATA = "$env:TEMP\cd-proto-appdata"          # keeps your real settings and history untouched
$env:PROTO_HISTORY = '1'                              # B by default; PROTO_VARIANT=A for the other; PROTO_FAIL=1 makes the summary fail
dotnet run --project src/CouchDebrief.App
```

Scratch files in `%TEMP%\cd-history-restarts-proto` (wiped at start), fixture games, fake coach; no real replays, settings or AI. Keys: **G** game start/close, **S** save a replay, **D** save the last one again (duplicate), **R** restart the app (rebuild from disk), **N** next morning + restart, **←/→** variant. Try: G, S, S, S, G, then R or N.

Re-capture: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeHistoryRestartsStages"` with `SCREENSHOT_DIR` set to this folder's `screens-chosen`. Revert: `git apply -R …/prototype.patch`.

## Decision (2026-12-18)

Michał chose **variant B, "Back on the couch"** ("B", 10:46 UTC, then "accepted" at 10:46 UTC), after seeing A and B side by side (same night, next morning). No tweaks. The approval covers B ported onto the new main (player picker merged). After a restart John goes back to his usual line and his session summary sits as a quote inside the Tonight strip. He was shown these defaults and did not change them:

- The restored last session stays until Rocket League starts again, even days later. Time words: "Tonight", "Last night" or the weekday.
- A restart while Rocket League is running continues the same session, from Rocket League's process start time.
- If the summary failed that night, launch shows the numbers only and does not ask John again.
- A duplicate save shows the quiet "Saved twice, counted once" card: no take, no verdict, not counted, no extra AI call.
- Only the last session comes back; older sessions are stored but there is no screen to browse them.
- New file `debriefs.json` next to `history.json`; nothing existing is rewritten or migrated.
- Changing the coached player (player-picker, #6) must clear the debrief store too, if that lands first.

## Open questions (answered in Decision above)

1. A or B?
2. How long should a restored session stay? Assumed: until Rocket League starts again, even days later (the #3 rule). Alternative: drop it after e.g. 24 h.
3. A restored session whose summary never came back (AI failed or timed out that night, key set now): numbers only, no automatic AI call on launch (assumed). Or ask John again once on launch?
4. Duplicate save: one quiet "Saved twice" line (assumed), or remove the card entirely?
5. Only the last session comes back (assumed). Older sessions are stored in `debriefs.json`; a browsable list would be a later issue.
6. New file `debriefs.json` next to `history.json`; nothing existing is rewritten or migrated. OK?
