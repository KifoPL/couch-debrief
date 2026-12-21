# Prototype: coach-resting (issue #61)

When the window loses focus and the header coach stops animating, the coach switches to one static resting frame (with a teal pause mark), so the app reads as paused, not frozen. Back in front, the normal clip resumes.

## Run it live

```powershell
# from the repo root, on a checkout of 0254f8c
git apply docs/design-mockups/coach-resting-prototype/prototype.patch
$env:PROTO_VARIANT = "A"            # A or B
dotnet run --project src/CouchDebrief.App
```

Alt-tab away to see the resting frame. A floating chip bottom right: ←/→ switch A/B, R previews the resting frame with the window in front. Revert with `git apply -R docs/design-mockups/coach-resting-prototype/prototype.patch`.

Re-capture: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeCoachRestingStages"` (writes `screens/`).

## Variants

Poses and the pause mark are the artist's (`art/README.md`, `art/resting-sheet-384.png`), wired into the real rig.

- **A. Settled back:** eyes shut in content upward arcs, chin up, soft smile, hands folded in the lap, a larger pause mark where the sleep z's would rise.
- **B. Waiting for you:** awake, relaxed lids looking straight at the player, chin propped on one hand, a smaller pause mark.

Stages per variant (`screens/<variant>/`):

- `<coach>-01-focused-{960x680,720x680,sprite3x}`: window in front, the normal idle clip.
- `<coach>-02-background-{960x680,720x680,sprite3x}`: window inactive, the resting frame.
- `tone-<tone>-<coach>-sprite3x`: the resting frame in every tone for every coach.
- `A/john-00-motion-off-focused-sprite3x`: motion off with the window in front keeps today's held pose (not resting).

## Motion

None, by design: the swap to the resting frame and back is an instant cut, drawn once on focus loss (issue requirement: no timer, no transition). On focus the coach starts the current state's clip from its start, as today.

## Open questions

1. A or B? A says "taking a break" most clearly at 168 px but its shut eyes sit closer to the days-off asleep mood; B is clearly awake ("waiting for you") but its chin-on-hand reads only at larger sizes.
2. Hidden to tray and minimised also switch to the resting frame (nobody sees it, but the first frame on restore before activation is the resting one). OK?
3. Headless windows start inactive, so the README screenshots would show the resting coach unless the screenshot tests activate the window. Assumed: README shots activate the window and keep today's look.
4. Should the tray icon also show the pause mark? Assumed no (out of scope).
5. The impeccable interview step could not ask the user from this subagent; decisions above were inferred from the issue and the brief.

## Decision (2026-12-21)

- Michał approved **variant B, "Waiting for you"** ("akceptuję B"). Variant A is dropped.
- Pose and pause mark: exactly the artist's B values in `art/README.md` (chin on one hand, relaxed open lids, softSmile, smaller teal `#2E9CA3` pause mark at [330, 116, 1.4, 1, 8°], drawn after the rig, never tinted). Same for John, Jane (lashes) and Jules (freckles), every tone.
- Zero cost while away: when the window is inactive, hidden or minimised, `JohnView` stops its timer and draws the resting frame once. No timer, no redraw loop, no transition. Back in front: the current state's clip plays from its start, as today. A state change while away keeps the resting frame.
- Motion off with the window in front keeps today's held pose (not resting).
- Open questions answered with the defaults I proposed and Michał did not object: minimised/hidden also rest; the tray icon gets no pause cue; README/screenshot tests activate the window so existing shots keep today's look.
- Drop the prototype's A/B switcher chip, the `PROTO_VARIANT` env var and the R preview key; they are prototype-only.
- Base re-checked: develop moved only by `156bb0a` (changelog), independent; new base SHA b8f6333b213911a142629d44a15fb0559c1ca3794db105752af1058dc505bc4f.
