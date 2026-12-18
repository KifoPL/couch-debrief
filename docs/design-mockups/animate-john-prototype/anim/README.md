# Animate John: animation rig and clips

Round 2. Round 1 morphed between poses; this is character animation: every part has its own keyframe track with its own timing, so the brows lead, the eyes dart, the body follows, and the cable, mouth and pillow arrive late.

## Files

| path | what |
|---|---|
| `john-anim.html` | the rig (inline SVG), the clip data and a ~150-line player. Open it in a browser: clip buttons, scrubber, speed, tone, dark background, "eyes follow the real mouse" |
| `clips.json` | every clip with all helpers expanded to plain keyframes and all shape names resolved to numbers (exported from the page with `JOHN.exportClips()`); this is the file to port |
| `gifs/<clip>.gif` | 336 x 252 (2x the 168 x 126 header slot), 30 fps, looping, on `#FFF9F2` |
| `gifs/<clip>-512.gif` | 512 x 384 review size |
| `gifs/idle-doze-to-sleep-dark.gif`, `gifs/notes-dark.gif` | samples on `#1D1B38` |
| `gifs/all.gif` | contact sheet, all ten clips at 256 x 192 (8 s loop) |
| `gifs/all-168.gif` | the same sheet at the real header size, 168 x 126 per clip |
| `gifs/roast-tones.gif` | gentle, honest, savage side by side |
| `../art/john-rig-anim.svg` | one frame of the rig as a plain SVG (hands out), for looking at the new parts |

Frame capture: `john-anim.html?clip=<name>&t=<ms>` renders that one frame with no UI and sets `window.__ready`. Optional `&bg=dark`, `&tone=gentle|honest|savage`. For a sequence, call `JOHN.frame(name, tMs)` with rising `t` in one page; the GIFs were made that way at 1024 x 768 and scaled down with ffmpeg (lanczos, 64-colour palette, no dither).

## Stage

viewBox `-42 40 596 447` (4:3). The scene is `john-couch.svg` in its 512 frame, cropped: couch, pillow (`cushion`), `seat-shadow`, John at `translate(226,262) rotate(-7) scale(0.66) translate(-256,-262)`. Everything inside `john` is in John's own 512 frame, as in `docs/john-expressions.md`.

## Rig parts and pivots

Draw order: `couch`, `cushion-pivot`, `seat-shadow`, `john` > `john-pivot` > (`cable`, `brow-left`, `brow-right`, `body`, `stick-left`, `stick-right`, `mouth`, `prop-notepad` > `prop-pen`, `hand-left`, `hand-right`), then `zzz`, `cursor`.

| id | new? | pivot (John frame unless noted) | driven by |
|---|---|---|---|
| `john` | | placement transform; y moves with `seat.dip` | `seat.dip` |
| `john-pivot` | new | bottom of the grips (256, 424): translate, rotate, squash/stretch, puff | `body.x`, `body.y`, `body.rot`, `body.sq`, `body.puff` |
| `cable` | | root (256, 126); the six other points move by 8, 22, 42, 68, 84, 100 % of the tip offset | tip spring + `cable` |
| `brow-left/right` | | (186, 117), (326, 117) | `brows`, plus half the face offset |
| `stick-left/right` | | (186, 206), (326, 206); scaled for the blink squash | face offset, `eyes.s`, `blink` |
| `cap-*`, `lid-*`, `lowlid-*`, `lidline-*` | | stick-local, lid model from the expressions doc | `look`, `cap.s`, `lids`, `blink` |
| `mouth` | | (256, 300) | `mouth`, `mouth.pos`, `mouth.s`, `mouth.rot`, mouth spring |
| `hand-left`, `hand-right` > `-shadow`, `-shape`, `-crease` | new | centre of the mitt; `hand-right` is the same path mirrored | `handL`, `handR` |
| `prop-notepad`, `prop-pen` | from round 1 | pad centre; the pen is a child of the pad, origin at the nib tip | `pad`, `pad.lines`, `pen` |
| `z-1..3` | new | centre of the glyph, stage coords | `z1..z3` |
| `cursor` | new | arrow tip, stage coords | `cursor` |
| `couch-seat`, `cushion-pivot`, `seat-shadow` | | seat top edge; pillow centre (378, 330) | `seat.dip`, `cushion`, body height |

Hands are floating mitts in the shell colour with a shade outline and a flat offset shadow (the same idea as the floating mouth). At rest they sit inside the grips at scale 0, so idle John has no hands; they pop out of the grips when a clip needs them. In `notes` they ride the props (`attach: { handL: 'pad', handR: 'pen' }`): the left one grips the pad corner, the right one sits on the pencil. All shell and shade fills use two CSS variables, so the tone tint is the same two-hex swap as `JohnTint`.

New shapes (all keep the node counts of the expressions doc, so they lerp with the old ones):

- lids: `alert`, `wide`, `heavy`, `happyShut`, `squint`, `sly`, `skeptic`, `flat`, next to `smug`, `shocked`, `closed`, `happy`, `roast`, `notes`.
- brows: `up`, `angry`, `oneUp`, `worry`, next to the pose ones.
- mouths: `laughOpen`, `laughShut` (with teeth), `smirk`, `chuckle`, `softSmile`, `yawn`, `tense` (with teeth), `concentrate`, `sleepFlat`.

The numbers are in `LIB` in the HTML and already inlined in `clips.json`.

## Channels

A clip is `{ duration, tracks }`. A track is a list of keys `[timeMs, value, ease]` on one channel; the ease shapes the segment that ends at that key (default `io`). Before the first key the first value holds, after the last the last. A track named `channel+label` is added to the channel's base track, so breath, laugh bounce and blink dips are layers. Values are numbers or number arrays; every in-between is a component lerp.

| channel | value | rest |
|---|---|---|
| `body.x`, `body.y` | John units | 0 |
| `body.rot` | degrees about (256, 424) | 0 |
| `body.sq` | stretch: scaleY = 1 + sq, scaleX = 1 - 0.55 sq | 0 |
| `body.puff` | uniform scale about (256, 424) | 1 |
| `face` | (dx, dy) of sticks and mouth; brows take half | 0, 0 |
| `look` | (dx, dy) of both caps, clamped to radius 23 | 10, 9 |
| `cap.s` | cap scale | 1 |
| `eyes.s` | (sx, sy) of both stick groups | 1, 1 |
| `lids` | 12 numbers: left upper, left lower, right upper, right lower, each (yl, yr, sag) | smug |
| `blink` | 0..1, pulls both lids to (10, 10, 10); also squashes the stick 9 % in y, widens it 5 % | 0 |
| `brows` | (dx, dy, deg) left, then right | smug |
| `mouth` | 53 numbers: shape (26), teeth (26), dimple opacity | smug |
| `mouth.pos`, `mouth.s`, `mouth.rot` | offset, scale, degrees | 0, 1, 0 |
| `cable` | keyed tip offset (droop, perk) on top of the spring | 0, 0 |
| `handL`, `handR` | x, y, deg, scale; with `attach` they are offsets from the prop | in the grips, scale 0 |
| `pad` | x, y, deg, scale | off, scale 0 |
| `pad.lines` | reveal 0..1 of the three written lines (stroke-dashoffset) | 0 |
| `pen` | tip x, y, deg, scale in notepad coords | scale 0 |
| `z1..z3` | stage x, y, scale, opacity, deg | hidden |
| `seat.dip` | seat compression in stage units; John and the shadow sink with it | 0 |
| `cushion` | pillow dy, extra deg | 0, 0 |
| `cursor` | stage x, y, opacity | hidden |
| `lookW` | 0 = keyed `look`, 1 = caps follow the cursor | 0 |

Easings: `lin`, `in`, `out`, `io` (quad), `in3`, `out3`, `io3` (cubic), `sine`, `back` (overshoot 1.70), `backBig` (3.2), `inBack`, `hold`. Formulas are at the top of the script.

Derived in `apply()`, not keyed:

- the upper lid rides the gaze: `yl, yr += 0.35 * (cap dy - 8)`;
- parallax: sticks slide `0.2 * (look dx - 10), 0.14 * (look dy - 9)` toward where he looks, the mouth `0.26 / 0.14`, the brows half the stick amount;
- the seat shadow narrows and fades while he is in the air.

## Simulated parts

Three things are springs instead of keys, stepped at a fixed 120 Hz so a given time always gives the same frame. Each is `a = w^2 (target - p) - 2 zeta w v`, `w = 2 pi hz`.

| spring | target | hz | zeta | effect |
|---|---|---|---|---|
| `tip` | where the cable tip would be if it were rigid, after the body transform | 2.1 | 0.30 | the cable whips behind a jump, sways after a laugh (max 46 units) |
| `face` | the shell point (256, 230) | 3.6 | 0.50 | sticks trail the shell by 55 % of the lag (max 9) |
| `mouth` | same point | 2.6 | 0.42 | the floating mouth lags and wobbles more (60 %, max 12) |
| `eyeL`, `eyeR` | per-eye gaze target | 5.2 | 0.62 | cursor-follow smoothing with a small overshoot |

The simulation warms up over the 2.5 s before the requested time (wrapping round the loop), which is why the loops close. To port without a simulation, sample `JOHN.frame` output at 30 fps and bake those four offsets as tracks.

Cursor follow: for each eye, `d = cursor - eye centre` in stage units; the cap goes `23 * (1 - exp(-|d| / 70))` units along `d` (rotated by John's 7 degrees), so far cursors pin the cap to the rim and a cursor between the eyes makes him cross-eyed. The target is `lerp(keyed look, cursor look, lookW)` and the spring smooths it. In the app: `lookW = 1` while the cursor moved in the last second, ease to 0 over about 550 ms after that, 0 while asleep.

## Helpers (already expanded in `clips.json`)

| helper | emits |
|---|---|
| `breath(D, n, a)` | `body.sq+breath` rising `a` over 45 % of the period and falling over the rest (`sine`); the brows 140 ms later, the mouth 260 ms, the cable tip 420 ms |
| `blinks([...])` | close 75 ms (`in`), hold 35 ms, open 150 ms (`out3`); brows dip 2.5 and caps drop 2.5 about 30 ms late; `[t, 'double']` repeats after 300 ms |
| `looks(start, [[t, x, y]...])` | saccade: 70 ms to 14 % past the target (`out3`), 90 ms back (`io`) |
| `laugh(t0, n, P, amp, ...)` | per "ha": squash `-amp` by 30 % of the period (`out`), rebound `+0.55 amp` by 72 % (`io`); brows 50 ms late; mouth open on the squash, half shut on the rebound; amplitude swells over the first two and decays over the last three |
| `zz(t0, dur, D)` | one z: rise 90, drift 44, scale 0.4 to 1.55, sway +-10 degrees, fade in 18 %, out from 80 % |
| `scribble(t0, t1, x0, x1, y)` | pen zigzag along a line, one stroke per ~85 ms, with a +-4 degree wobble |
| `cyc(D, T, lag, hi, up)` | the periodic rise and fall the others are built on |

## Clips

All 8 s except `idle-sleep` (4 s). Every clip starts and ends on the idle pose (smug, look 10, 9), so any reaction can follow `idle-sit` and return to it. Reactions carry `segments: { in, loop, out }` in ms: play `in`, hold or repeat the middle while the state lasts, play `out`.

| clip | beats (ms) | notes on timing |
|---|---|---|
| `idle-sit` | saccades at 800, 1700, 3000, 3900, 4900, 6050, 6950; curious look up-left 1580-3100; cheeky look at the viewer 4800-6100; blinks 3010, 4420 (double), 6180, 7560 | two breaths of 4 s (amp 0.022); brows start 120 ms before the lids open, the mouth 140 ms after; the body turns 200-600 ms after the eyes (`io`); cable sways on a 2 s cycle |
| `idle-cursor-follow` | cursor in from the right 0-650, left 1400, down 2050, between the eyes 2850-3250 (cross-eyed, worried brows), to the pillow 3800 and stops; eyes hold, then drift to centre 4600-5150; cursor moves again 5000-6950 while he nods off (half-hearted tracking 5300-6300, asleep 6350); cursor wiggles over him 6950-7340, he starts awake 7430 and tracks it home | cursor moves are `io3`; body leans about 2.6 degrees toward the cursor, 150-300 ms behind |
| `idle-doze-to-sleep` | lids sag 450-1250; fights it 1330-1480 (brows up, `back`); nods off 1750-2450 (accelerating, `in`); jerks awake 2560-2740 (stretch, pin-point caps, darts left 2920, right 3150); yawn with a hand to the mouth 3300-4050; sinks 4050-4700; sleeps, one slow breath 4550-7180 (amp 0.05), z at 5150 and 6050; snort and wake 7250-7850 | the wake at the end is the loop point; in the app go from 4700 into `idle-sleep` instead |
| `idle-sleep` | one 4 s breath (amp 0.05), mouth puffs on the exhale, z at 2250 and 3450 (the second wraps the loop) | brows 200 ms, mouth 320 ms, cable 520 ms behind the body |
| `watching` | notices 330-600 (brows, then eyes, then lids); pulls back 520-780, leans in 780-1250 (`io3`); smooth pursuit 1500-2900; flinch 2880-2990 (squash -0.09 in 80 ms, caps 0.7, hands to cheeks 3090, pillow jolts); breathes out 3500-4250; follows the play left 4000-4750 and back right 4850-5250 with two excited hops; rears up 5330-5850 (stretch 0.1, hands up); slumps 5850-6500; back to smug 7100-7500 | four breaths of 2 s (amp 0.015) |
| `notes` | glance down 300, dip 380-560, pad up 480-900 (`back`), pen in 700-1100; line 1 1300-2380; looks up at the screen 2470-3290 (pen lifts); line 2 3520-4380; taps the pen 4520-4960 with one brow up; line 3 5200-5700; full stop 5950 (body and pad jolt); satisfied 6080-6600; puts it away 6700-7150 | the caps ride the pen tip along each line; the mouth slides sideways with the writing |
| `roast-gentle` | brows drop 300-470; squint and pressed smirk 390-990 with a tremble 700-990; leans in 990-1230 (`back`); three soft chuckles from 1500 (430 ms each, amp 0.03) behind a raised hand; bashful look away 2910; two more from 4250; settles 5110-7100 with one late "heh" 6310 | lean 3.5 degrees, eyes closed in arcs while chuckling |
| `roast-honest` | same build-up; five "ha"s from 1450 (340 ms, amp 0.05), one seat slap 2010; breath 3150-4010; four more from 4050 (330 ms, amp 0.04), slap 4530; settles 5370-7400, "heh" 6570 | lean 6, thrown back -4 while laughing |
| `roast-savage` | same build-up at full size; six "ha"s from 1400 (300 ms, amp 0.08), both hands drumming the seat, pillow jumping; big gasp 3300-3860 (stretch 0.11, brows up); seven more from 3900 (280 ms, amp 0.075); wipes a tear 6280-6960; "heh" 7060 | lean 8, thrown back -9 to -12; the tint is the Savage one |
| `proud` | eyes pop 280-480; crouch 640-1050 (squash -0.14, `out3`); launch 1050-1170 (stretch 0.16), apex 1320 (52 up), fists up 60-100 ms behind the body; lands 1540-1560 (squash -0.15, seat dips 9, pillow hops 1600-2010); rebound and settle to 2300; puffed up 1.085 from 1950, eyes shut happy; two fist pumps 2500, 2810; wiggle 3700-5350; lets the air out 5950-6900 | the cable trails the jump and is perked up while he is proud |

## Porting notes

- The evaluator is `sample()` plus `evalClip()` (about 30 lines): per channel, find the segment, apply the ease, lerp, add the layers. `apply()` is the only place that knows about SVG.
- Lid and mouth paths are rebuilt from numbers every frame (same builders as the expressions doc).
- Tone: the roast clips set `tone`; everything else follows the app's setting.

## Known weak spots

- Hands are mitts without fingers. Over the body they rely on the shade outline; at 168 x 126 the gentle "hand in front of the mouth" reads as a blob next to the mouth.
- The pencil is mostly hidden by the hand that holds it; at 168 x 126 the writing reads from the pad lines appearing and the eyes, not from the pencil.
- The grips are still one path with the shell, so "arms" are only the floating hands; the body does not bend.
- `idle-cursor-follow` falls asleep in about 1.3 s to fit 8 s; the real thing should take as long as `idle-doze-to-sleep`.
- GIF timing is 30 fps rounded to GIF's 10 ms ticks (frames alternate 30 and 40 ms), so the GIFs run about 3 % slow against the HTML.
