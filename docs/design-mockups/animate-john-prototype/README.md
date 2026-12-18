# Prototype: animate-john (issue #12)

John's face changes with what he is doing (asleep or idle → watching → taking notes → roasting) and morphs between poses in the dashboard header and the tray.

## Run it live

```powershell
# from the repo root, on a checkout of 161889c
git apply docs/design-mockups/animate-john-prototype/prototype.patch
$env:PROTO_VARIANT = "B"     # A, B or C; ←/→ or the floating switcher change it live
dotnet run --project src/CouchDebrief.App
```

Fixture data only (no real replays, settings or AI). The floating bar bottom right: ←/→ variant, "Game starts/ends", "Save a replay" (reading takes 0.9 s, the fake AI 2.5 s; it alternates a loss and a win). The fake AI answers with the game's stat line, not invented coach lines. Revert with `git apply -R docs/design-mockups/animate-john-prototype/prototype.patch`.

Re-capture: `$env:PROTO_SHOTS = "1"; dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeAnimateJohnStages"` (without `PROTO_SHOTS` the class does nothing, so the normal suite keeps one Avalonia session).

## States (same in every variant)

`screens/states/state-<nn>-<state>-<960x680|720x680>.png`: 01 idle (asleep, three days off), 02 watching (game running), 03 notes (replay saved, take pending), 04 roast-loss, 05 roast-win.

## Variants

- **A · Crossfade** (motion.md's rule today): the new pose fades in over the old, 240 ms, cubic ease-out. No loop (the pending bar is the indicator). Tray swaps icons. Simple, but mid-fade shows a double face (two pairs of pupils, two mouths): `screens/A/*-strip.png`.
- **B · Morph**: every part travels: pupils slide, lids roll, brows tilt, the mouth reshapes, props fade, 320 ms exponential ease-out (all poses share node counts, so the frame is a straight lerp of the numbers). While taking notes his eyes read across the pad, a line at a time (2.4 s a line), and the pen tilts about its nib. Tray swaps icons (no pixel in-betweens yet).
- **C · Blink-cut**: a cartoon cut: the eyes shut on the old face, the face swaps behind closed eyes, the eyes open on the new one: six held drawings, 400 ms. The reading loop steps through four held glances. The tray blinks too: old → blink icon → new, 90 ms a frame.

Per variant and change: `screens/<V>/<change>-<nn>-<ms>ms.png` (8 frames, hero row, 960 wide) and `<change>-strip.png` (John at 2x, the 8 frames side by side); `tray-<change>.png` (16/32 icons on dark and light taskbars, 4x and actual size); B and C also `t5-notes-reading-strip.png`. Changes: t1 game starts (asleep → watching), t2 replay saved (watching → notes), t3 take after a loss (notes → roast), t4 take after a win (notes → proud).

## Motion (per flow, one line each)

- Game starts/ends: John's face changes (variant's transition); the status line changes at once.
- Replay saved: the face goes to notes as soon as the replay lands; the reading loop (B, C) starts when the change ends and runs until the take arrives or fails.
- Take arrives: notes → roast (loss) or proud (win); the bubble text fades and rises 8 px over 200 ms as today. The face changes once; it never changes mid-sentence afterwards.
- Blink: every 3–7 s, 140 ms, now John's own face with the eyes shut (was the smug blink drawing for every mood); not while taking notes or mid-change.
- Windows animations off: changes snap, no loop.

## Open questions

1. Roasting after a loss: the new `roast` face (assumed) or keep `unimpressed`? Wins keep `proud`.
2. Should the take-error states (bad key, timeout) show a face of their own (for example `shocked`), or fall back to the mood face (assumed)?
3. Tray: change only on state changes (assumed), or also a slow notes loop in the tray while a take is pending? (Principle 3: invisible while you play.)
4. Should the tray tooltip say what John is doing (assumed: the hero note), or stay "Couch Debrief"?
5. B's reading loop is the only loop in the app: keep it, or also show the pending bar (both today in the prototype)?
6. Header John is rendered to a 2x bitmap per frame (the Svg control loads asynchronously and ignores opacity). Fine at 100–200 % scaling; at 300 % it softens slightly. Acceptable, or render at the window's scaling?

## Decision (2026-12-18)

Round 1 (variants A crossfade, B morph, C blink-cut) was **rejected** ("not real animations"). Round 2, the character animation in `anim/`, was **approved** by Michał ("omg amazing, exactly what I wanted") after he saw the GIFs in `anim/gifs/`. Build exactly that. Where this section and `brief.md` disagree, this section wins. `brief.md`'s state table (`JohnState` Idle/Watching/Notes/Roasting, when each starts and ends) and acceptance criteria 1, 2, 5 and 8 still hold; the round-1 morph/variant/timeline items do not.

- **Source of truth for motion:** `anim/john-anim.html` (rig, players, springs) and `anim/clips.json` (every clip as plain keyframes), described in `anim/README.md`. Port the rig and the clips to Avalonia faithfully: same parts, pivots, channels, timings, easings and springs. The approved look is the GIFs in `anim/gifs/`; the real app must match them frame for frame within reason. Use the `impeccable` skill for the UI work.
- **Where:** the dashboard header John (168×126) plays the clips. He sits on the couch, as in the GIFs.
- **Idle (game not running):** `idle-sit` loops: breathing, blinks (sometimes double), saccades with overshoot, cable sway. While idle, his eyes (thumbstick caps) follow the mouse cursor with the spring smoothing from `idle-cursor-follow`, cross-eyed when the cursor is between them, and drift back to centre when the cursor stops moving or leaves. After a long stretch with no game, he dozes (`idle-doze-to-sleep`), then holds `idle-sleep`. While asleep his eyes do not follow the cursor. Moving the cursor over him wakes him with a start, as at the end of `idle-cursor-follow`. The CoachMood "asleep" case (days off) starts him in sleep.
- **Watching (game running):** the `watching` clip.
- **Notes (replay saved until the take is in):** the `notes` clip; it starts the moment the replay lands.
- **Roasting (the take holds the bubble), after a loss:** the roast clip for the current coach tone: gentle → `roast-gentle`, honest → `roast-honest`, savage → `roast-savage`, with the matching tint (same two-hex swap as `JohnTint`). **After a win:** `proud`.
- **Transitions:** every reaction plays its `in` segment from idle, its `loop` while the state lasts, and its `out` back to idle, using the segment times in `clips.json`. Never a cut or a crossfade between faces.
- **Tray icon:** unchanged from the brief: the artist's 16/32 px icon for the current state, swapped on state changes, never animated, never tinted; tooltip is the hero note.
- **Windows animations off (or `Motion = false`):** no loops and no springs; John shows the static held pose of the current state.
- **Performance:** animate only while the window is visible; stop all timers when it is hidden or minimised to the tray.
- **Design rules change:** `DESIGN.md`, `.impeccable/design-full.md` and `.agents/skills/ship-feature/references/motion.md` currently say nothing loops and mood changes crossfade. Update them: John's character animation is the one sanctioned exception (idle loops, reactions with anticipation, squash and stretch); everything else in the app keeps the old motion rules. Update `docs/john-expressions.md` with the new rig parts (pivot, hands, couch, z's).
- **Assets to commit:** `anim/john-anim.html`, `anim/clips.json`, `anim/README.md`, the 336 px GIFs and the sheets (`all-168.gif`, `roast-tones.gif`). Not the `-512` GIFs or `all.gif` (size).
- **Open questions from round 1, settled by default (not raised again):** roast after a loss uses the new roast clips, wins use proud; take errors fall back to the idle loop; the tray changes on state changes only; the tooltip is the hero note; there is no pending bar on top of the notes clip unless a test or rule needs one.
- **Known weak spots, accepted as is:** mitt hands with no fingers; the pencil mostly hidden by the hand.
- **Base:** rebased onto origin/main 26fe4d7 after approval. Main touched `MainViewModel.cs` and `MainWindow.axaml` (player picker, AI provider) but not the header John, so the approval holds.
- **Merging:** Michał gives a written OK before the PR is merged. Ship up to a green PR, then stop and ask.

### Settled during build (2026-12-18)

- **Reaction to reaction (e.g. watching → notes, notes → roast):** skip the old clip's `out`. Blend into the new clip's `in` over the 220 ms pose blend, so the pad comes up within about 0.7 s of the replay landing. "Notes starts the moment the replay lands" wins over "out back to idle". `out` plays only when returning to idle.
- **Doze delay:** 3 minutes idle with no cursor movement over the window.
- **Reshowing the window** restarts the current state's `in`.
- **Fixed along the way:** a replay saved after Rocket League closed showed John taking notes while the note said "John is on the couch until Rocket League starts." The note (and tray tooltip) now say he is taking notes whenever a take is pending or a replay is being read, game running or not.
