# Brief: coach-resting

**Request:** when the Couch Debrief window is in the background (inactive, hidden to the tray or minimised) and the header coach stops animating, show a static "resting" frame so the user can tell the app is paused, not frozen.

- Type: feature
- Issue: #61 "Show the coach resting while the window is in the background"
- Branch: `feature/coach-resting`
- Base SHA: `b8f6333b213911a142629d44a15fb0559c1ca3794db105752af1058dc505bc4f` (origin/develop)
- Chosen variant: **B, "Waiting for you"** (approved 2026-12-21, see README `## Decision (2026-12-21)`). Reference screens: `screens-chosen/`. The prototype patch contains A and B; implement only B: drop `JohnRest.Variant`, the A pose and mark values, the switcher chip, `PROTO_VARIANT`, the R preview key (`JohnView.ForceRest`, `Refresh()`) and `PrototypeCoachRestingStages`.

## Affected areas and files

| Area | File | Change |
|---|---|---|
| Header coach view | `src/CouchDebrief.App/John/JohnView.cs` | new `Resting` state: set in `Restart()` when the window exists but is not (visible, active, not minimised); builds one resting `JohnFrame` and invalidates once. `Render` draws the pause mark after the rig while resting. Motion off with the window in front keeps the held pose (`JohnDirector.Held`). |
| Resting pose and mark | new `src/CouchDebrief.App/John/JohnRest.cs` (prototype; may fold into `JohnRig`/`JohnClips`) | variant B's pose: body.rot -2, body.y 3, body.sq -0.025, seat.dip 2, face [0,0], look [0,6], lids [-22,-22,-4,42,42,-10,-22,-22,-4,42,42,-10], brows [0,-6,3,0,-6,-3], mouth `softSmile` (dimple 0, teeth collapsed), mouth.s [1.15,1.15], cable [8,18], handL [178,350,-24,1], handR default (hidden), every other channel default, springs at rest, blink 0, not tracking; and B's pause mark at [330, 116, scale 1.4, opacity 1, 8°] (stage coords, teal `#2E9CA3`, `ZLine`-style pen 8, round caps, path `M-8,-12 L-8,12 M8,-12 L8,12`, z-style transform) |
| Rig | `src/CouchDebrief.App/John/JohnRig.cs` | read only (Draw, Targets, Lashes, Freckles); optionally the pause mark moves here beside the z's |
| Director | `src/CouchDebrief.App/John/JohnDirector.cs` | unchanged |
| Clips | `src/CouchDebrief.App/Assets/john/anim/clips.json` | unchanged (pose is not a clip) |
| Main window | `src/CouchDebrief.App/Views/MainWindow.axaml(.cs)` | no change (the prototype switcher is not shipped) |
| Tray icon | `src/CouchDebrief.App/John/TrayJohn.cs` | unchanged (out of scope) |
| Tests | `tests/CouchDebrief.Tests/JohnTests.cs`, `ScreenshotTests*.cs` | new headless tests: focus → background → focus per coach (He/She/They), resting frame never starts the timer; existing `Animating == false` tests still hold. Headless windows start inactive, so every existing screenshot test that shows `MainWindow` without `Activate()` would render the resting frame: decided, those tests activate the window so README and existing shots keep today's look; the new resting tests deactivate it. |
| Art | `docs/design-mockups/coach-resting-prototype/art/` | the artist's SVG/PNG reference for A and B, all three coaches |

## Acceptance criteria

1. Window shown but inactive, hidden or minimised → `JohnView.Resting == true`, `Animating == false`, `Director == null`, frame pose equals variant B's resting pose, B's pause mark drawn.
2. Window activated again → `Resting == false`, `Animating == true`, `Director.Target` equals the current state's reaction (e.g. a game started while away → `"watching"`).
3. A state change (reaction, asleep, tone, coach) while in the background keeps the resting frame and never starts the timer.
4. `MainWindow.Motion == false` with the window in front → held pose of the state, `Resting == false`. In the background with motion off → resting frame.
5. Zero cost while unfocused: one frame built and drawn on focus loss; no timer, no redraw loop, no transition.
6. Renders for He/She/They (lashes, freckles) and Gentle/Honest/Savage (shell and shade tint; the mark stays teal).

## Decisions and assumptions

- Decided: "background" includes inactive, hidden to tray and minimised; the tray icon gets no pause cue.
- Decided: existing screenshot tests activate the window and keep today's look.
- Assumed: the pause mark is drawn by the view (or beside the z's in `JohnRig`), not a clips.json channel (the pose is static, not a clip).
- No text cue ("paused") anywhere; the sprite carries it.
- The bubble line and the status line under it do not change while resting.
