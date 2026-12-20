# Coach resting still

One held frame of the coach on the couch for when the window is in the background and the animation is stopped. It has to say "fine, paused, waiting for you": not frozen (so it must not look like a stopped idle frame) and not the days-off `asleep` mood (sagging closed lids, round mouth, drifting z's, slumped right).

Two options, each for John, Jane (lashes) and Jules (freckles).

| file | option | what it shows |
|---|---|---|
| `john-resting-a.svg`, `-a-jane.svg`, `-a-jules.svg` | A | settled back, eyes closed in content upward arcs, chin up, soft smile, both hands folded in the lap, a teal pause mark where the z's would be |
| `john-resting-b.svg`, `-b-jane.svg`, `-b-jules.svg` | B | awake and looking straight at you with relaxed lids, soft smile, chin propped on one hand, a smaller pause mark |

PNGs: `<name>-168-light|dark.png` (168 x 126, the header slot, stage crop) and `<name>-256-light|dark.png` (256 x 256, full frame), on `#FFF9F2` and `#1D1B38`. `resting-sheet-168.png` and `resting-sheet-384.png` show all six side by side (A he, she, they; B he, she, they) on both backgrounds.

## Frame

- viewBox `0 0 512 512`, the frame of `john-couch.svg`. The app shows the stage crop `-42 40 596 447` at 168 x 126.
- John sits at `translate(226, 262 + seat.dip) rotate(-7) scale(0.66) translate(-256,-262)`; inside it `john-pivot` carries the body channels about (256, 424). Everything inside is in John's 512 frame.
- No text, fonts or raster.

## Ids

The parts and draw order of `docs/john-expressions.md` (animation rig section), prefixed `resting-a-` or `resting-b-`: `couch` (`couch-back`, `couch-seat`, `couch-arm-left/right`), `cushion-pivot` > `cushion`, `seat-shadow`, `john` > `john-pivot` > `cable`, `brow-left/right`, `body` (`shell`, `dpad`, `button-a`, `button-b`), `stick-left/right` (`well`, `cap`, `lid`, `lowlid`, `lidline`, `rim`), `mouth` (`mouth-shadow`, `mouth-dimple`, `mouth-shape`, `mouth-teeth`), `hand-left`, `hand-right` (`-shadow`, `-shape`, `-crease`), then `pause`. Jane adds `lash-left/right`, Jules `freckles-left/right`. The three coach files of an option share the same ids.

## Pose, as rig channels

The SVGs are generated from these values with the maths of `JohnRig.Draw` (springs at rest, `blink` 0, not tracking the cursor), so the rig draws the same picture from a pose with these channels. Channels not listed keep their defaults.

| channel | A | B |
|---|---|---|
| `body.rot` | 4 | -2 |
| `body.y` | 4 | 3 |
| `body.sq` | -0.03 | -0.025 |
| `seat.dip` | 3 | 2 |
| `face` | [0, -7] | [0, 0] |
| `look` | [0, 8] | [0, 6] |
| `lids` | `happyShut`: [10,10,-34, 10,10,-34, 10,10,-34, 10,10,-34] | [-22,-22,-4, 42,42,-10, -22,-22,-4, 42,42,-10] |
| `brows` | [0,-5,4, 0,-5,-4] | [0,-6,3, 0,-6,-3] |
| `mouth` | `softSmile` | `softSmile` |
| `mouth.s` | [1, 1] | [1.15, 1.15] |
| `cable` | [14, 30] | [8, 18] |
| `handL` | [204, 366, -14, 0.9] | [178, 350, -24, 1] |
| `handR` | [308, 366, 14, 0.9] | default (hidden) |
| pause mark (x, y, scale, opacity, deg) | [334, 112, 1.7, 1, 8] | [330, 116, 1.4, 1, 8] |

`softSmile` = `M-34,-2 C-22,5 -10,8 0,8 C10,8 22,5 34,-2 C26,10 12,15 0,15 C-12,15 -26,10 -34,-2 Z`, teeth collapsed, dimple 0 (the numbers are in `clips.json`). No attachments: both hands are free, in John's frame.

A needs `look` y of 8 or more: the upper lid rides the gaze (`0.35 * (look.y - 8)`), and below 8 a sliver of the well shows between the closed lids.

## The one new part: `pause`

The rig has no pause glyph. It is the same construction as the z's: stage coordinates, drawn last, teal `#2E9CA3`, stroke 8, round caps (the `ZLine` pen), with the z transform (translate, rotate, scale).

```
d = M-8,-12 L-8,12 M8,-12 L8,12
```

It could ride a `z`-shaped channel (`[x, y, scale, opacity, deg]`). Without it the pose alone still differs from every idle frame (hands out, symmetric face), but the mark is what says "paused" rather than "resting".

## Why it does not read as asleep

| | asleep | resting A | resting B |
|---|---|---|---|
| lids | closed, sagging down (6, 6, 14) | closed, arched up (10, 10, -34) | open |
| mouth | small round `sleepO` | soft smile | soft smile |
| brows | dropped and drooping outward (7, -4 / 4) | lifted (-5) | lifted (-6) |
| extras | drifting z's | hands folded, pause mark | chin on hand, pause mark |

## Palette

John's own colours, nothing new: shell `#FF5B3A`, shade `#D43D22` (both follow the tone tint, hands included), ink `#1D1B38`, dish `#3B3866`, cream `#FFF9F2`, gold `#FFC531`, couch `#2E9CA3` / `#1F7781` / `#175A63`. The pause mark is couch teal `#2E9CA3`, like the z's, and is not tinted.

## At 168 x 126

- The pose and the pause mark read on both backgrounds. B's mark is about 9 px tall, A's about 11 px.
- A's closed-eye arcs are thin (the rig's 7 unit lash line is about 1.3 px here); the rims and the missing pupils carry "eyes closed", the arc direction is only clear from about 250 px up. Jane's lashes help.
- The hands are about 12 px each: A reads as "hands together in the lap", B's chin hand reads as a hand but the "propping the chin" idea is clearer at larger sizes.
