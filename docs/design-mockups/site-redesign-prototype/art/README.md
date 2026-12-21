# Site redesign art (variant A)

Art for the couchdebrief.com landing page redesign. Everything is flat SVG in the palette of `docs/john-expressions.md`; no raster, no fonts.

## Files

| file | viewBox | shown at | what |
|---|---|---|---|
| `couch-gentle.svg` | `0 108 512 384` | hero, 512 wide | John on the couch, Gentle tone: open relaxed lids, raised cheeks, soft brows, soft smile |
| `couch-savage.svg` | `0 108 512 384` | hero, 512 wide | Savage tone: lids slanted and narrowed, left brow pressed down, right brow up, wide smirk with the dimple |
| `couch-reading.svg` | `0 108 512 384` | "John reads it" section, 512 wide | John looks down at the replay token he holds in his lap, brows up, "o" mouth |
| `couch-impressed.svg` | `0 108 512 384` | beside the improving week, 512 wide | grudgingly impressed: left eye half shut, right eye open under a raised brow, small flat smile that lifts on one side |
| `replay-token.svg` | `0 0 512 512` | 96 px (also checked at 256) | the "saved replay" token: a yellow cartridge tile with a cream label, a play triangle and a tape window with two reels |
| `mouths.svg` | `0 0 2048 512` | not shown, parts sheet | four 512 cells (gentle, savage, reading, impressed) with the new mouths, lids and brows in the `john.svg` frame |

Honest is the existing `site/assets/art/couch-smug.svg`. The four couch files use its exact frame, couch, cushion, body, cable and John placement (`translate(226,262) rotate(-7) scale(0.66) translate(-256,-262)`), so they swap in place; only brows, sticks and mouth differ. This is the one exception to the square-viewBox rule.

PNG renders on the page background `#15142a`: `couch-*-512.png` (512 x 384), `replay-token-96.png`, `replay-token-256.png`, `mouths-preview.png` (1024 x 256).

## Ids

Couch files use the same unprefixed ids as `couch-smug.svg`: `couch` (`couch-back`, `couch-seat`, `couch-arm-left/right`), `cushion`, `seat-shadow`, `john` > `cable`, `brow-left/right`, `body` (`shell`, `dpad`, `button-a/b`), `stick-left/right` (`well-`, `cap-`, `lid-`, `lowlid-`, `lidline-`, `rim-`), `mouth` (`mouth-shadow`, `mouth-dimple`, `mouth-shape`).

`couch-reading.svg` adds, last inside `john` (512 frame): `prop-token` (the token at `translate(256,424) rotate(6) scale(0.34) translate(-256,-256)`, children `prop-token-edge`, `-body`, `-label`, `-play`, `-window`, `-reel-left/right`, `-tape`), then `hand-left` at (182, 430) rotated 14 and `hand-right` at (330, 436) rotated -2 and mirrored, both scale 0.9, each with `-shadow`, `-shape`, `-crease`. The hands are the mitts of the app's animation rig.

`replay-token.svg`: `replay-token` > `token-edge`, `token-body`, `token-label`, `token-play`, `token-window`, `token-reel-left/right`, `token-tape`.

`mouths.svg`: per cell a group `gentle` / `savage` / `reading` / `impressed` holding `<name>-guide` (ghost shell, context only), `brows-<name>` (`brows-<name>-left/right`), `lids-<name>` (per eye `lids-<name>-stick-`, `-lid-`, `-lowlid-`, `-lidline-`) and the mouth group: `mouth-gentle`, `mouth-smirk`, `mouth-flat` (each `-shadow`, `-dimple`, `-shape`). The reading cell has no mouth, it uses the rig's `MOUTH.o`.

## Adding the faces to `site/assets/john.js`

All shapes keep the rig's node counts, so they are plain number sets for its tables. Lids are `[L upper yl, yr, sag, L lower yl, yr, sag, R upper ..., R lower ...]`, brows are `(dx, dy, deg)` left then right, mouths are the 26 path numbers plus the dimple opacity.

```js
// LIDS
gentle:    [-38, -38, -5, 40, 40, -12, -38, -38, -5, 40, 40, -12],
savage:    [-24, 0, 0, 46, 46, -4, 0, -24, 0, 46, 46, -4],
reading:   [-44, -44, -2, 60, 60, 0, -44, -44, -2, 60, 60, 0],
impressed: [-12, -10, 0, 60, 60, 0, -34, -38, -2, 56, 56, -3],
// BROWS
gentle:    [0, -5, 4, 0, -5, -4],
savage:    [0, 6, 11, 0, -15, -9],
reading:   [0, -11, 3, 0, -12, -3],   // = the existing BROWS.up
impressed: [0, 4, 2, 0, -17, -8],
// MOUTH
gentle: nums('M-34,-2 C-22,5 -10,8 0,8 C10,8 22,5 34,-2 C26,10 12,15 0,15 C-12,15 -26,10 -34,-2 Z').concat(0),      // mouth-gentle
smirk:  nums('M-44,5 C-28,11 -6,13 8,10 C24,6 40,-8 51,-26 C45,0 29,20 6,22 C-14,23 -34,17 -44,5 Z').concat(1),      // mouth-smirk (savage)
flat:   nums('M-30,2 C-20,4.5 -8,5.5 2,5 C14,4.5 24,1 33,-6 C26,3 14,9 2,9.5 C-9,10 -21,7.5 -30,2 Z').concat(0),     // mouth-flat (impressed)
```

Resting gaze (`look`) used in the stills: gentle (4, 3), savage (13, 7), reading (2, 21), impressed (14, 1).

The stills are the frame the rig draws for these inputs with its springs at rest: they include the rig's gaze offsets (upper lid `+0.35 * (look.y - 8)`, sticks shifted by `0.2 / 0.14` of the gaze, mouth by `0.26 / 0.14`, brows by half the stick shift). So a still and the live rig line up when one replaces the other. `mouths.svg` is drawn at the rig's rest gaze (10, 9), where those offsets are zero, so its coordinates are the raw table values.

Not in the rig yet: the lower lid of the right eye in `impressed` and both lower lids in `gentle` and `savage` are not at 60, which the rig already supports through the lower triplet. The token and the hands of `couch-reading.svg` are new nodes for the rig (append after `j-mouth` inside `j-pivot`).

## Palette

| role | hex |
|---|---|
| shell / shade | `#FF5B3A` / `#D43D22` |
| ink / cap dish | `#1D1B38` / `#3B3866` |
| cream (wells, token label, reels) | `#FFF9F2` |
| yellow (buttons, cushion, token body) / token edge | `#FFC531` / `#E59F12` |
| couch seat / back / feet, token tape | `#2E9CA3` / `#1F7781` / `#175A63` |
| token play triangle | `#FF5B3A` |

The faces keep the Honest shell colours so swapping poses does not flash. The app's tone tints (Gentle `#FF8468` / `#E25C48`, Savage `#EE3D2A` / `#BC2618`) can be applied by replacing the two shell hexes.
