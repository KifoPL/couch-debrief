# Coach tone portraits

Three portraits of John for the coach tone picker (Gentle / Honest / Savage). Bust crop on a rounded tile, no couch.

| file | tone | what it shows |
|---|---|---|
| `john-tone-gentle.svg` | Gentle | eyes closed in happy arcs, pink blush, soft smile, three hearts |
| `john-tone-honest.svg` | Honest | gold monocle on the right eye (cap enlarged behind the lens), left brow raised, flat mouth |
| `john-tone-savage.svg` | Savage | red-hot shell, slanted angry lids and brows, censor bar with `# $ % !` over the mouth, anger mark |

## Frame

- viewBox `0 0 512 512`, square. Everything is clipped to a rounded tile (`<tone>-clip`, rx 116) filled by `<tone>-bg`.
- `<tone>-john` holds the `john.svg` geometry unchanged with one transform: `translate(256,256) scale(1.25) translate(-256,-243)`. The shell runs about 26 px past the tile on each side, so keep the clip if you hide the background.
- Intended render size: 48 to 72 px in the picker rows; checked at 64 and 256 on light (`#FFF9F2`) and dark (`#1D1B38`). The tile carries its own background, so there are no theme variants.
- No text, fonts or raster: the swear symbols are stroked paths.

## Ids

Same parts and draw order as `docs/john-expressions.md`, prefixed with the tone (`gentle-`, `honest-`, `savage-`): `john`, `cable`, `brow-left/right`, `body` (`shell`, `dpad`, `button-a`, `button-b`), `stick-left/right` (`well`, `cap`, `lid`, `lowlid`, `lidline`, `rim`), `mouth` (`mouth-shadow`, `mouth-dimple`, `mouth-shape`, `mouth-teeth`). Lids are generated from the lid model, so node counts match the other expressions.

Extra parts:

| tone | ids | where |
|---|---|---|
| gentle | `gentle-blush-left/right` | inside `john`, between body and sticks |
| gentle | `gentle-hearts` > `gentle-heart-1/2/3` | tile frame, on top |
| honest | `honest-monocle` > `-cord`, `-glass`, `-glint`, `-frame`, `-frame-detail`, `-loop` | inside `john`, after `stick-right`, origin = right stick centre |
| savage | `savage-censor` > `-shadow`, `-bar`, `-symbols` (`savage-symbol-hash/dollar/percent/bang`) | inside `john`, after `mouth`, origin (256, 308), rotated -4 |
| savage | `savage-anger` | tile frame, on top |

## Pose values

cap = (dx, dy, scale), lids = (yl, yr, sag), brow = (dx, dy, deg), as in the expressions doc.

| tone | eye | cap | upper lid | lower lid | lidline width | brow |
|---|---|---|---|---|---|---|
| gentle | both | (0, 4, 1) | (10, 10, -34) | (10, 10, -34) | 13 | (0, -8, +5 left / -5 right) |
| honest | left | (10, 0, 1) | (-46, -40, 0) | (60, 60, 0) | 7 | (0, -16, 8) |
| honest | right | (-4, 3, 1.16) | (-26, -34, 0) | (47, 47, -6) | 9 | (0, 6, -3) |
| savage | left | (8, 8, 0.82) | (-40, 4, 0) | (44, 44, -6) | 12 | (0, -4, 14) |
| savage | right | (-8, 8, 0.82) | (4, -40, 0) | (44, 44, -6) | 12 | (0, -4, -14) |

Under the censor bar the savage mouth is a normal `mouth-shape` (a snarl), so the bar can slide or fade in.

## Palette

John's own colours (shell `#FF5B3A`, shade `#D43D22` in Honest; Gentle and Savage recolour them, see below; ink `#1D1B38`, dish `#3B3866`, cream `#FFF9F2`, gold `#FFC531` / `#E59F12`) plus:

| role | hex |
|---|---|
| gentle shell / shade (lighter, same as the Gentle tone tint) | `#FF8468` / `#E25C48` |
| gentle tile | `#FFD6DE` |
| gentle blush | `#FFB3C6` |
| gentle hearts (cream outline) | `#E3122F` |
| honest tile (couch seat teal) | `#2E9CA3` |
| savage shell / shade | `#EA2A1F` / `#A31612` |
| savage tile | `#4A0F1B` |

## Settings header: engineer John

`john-settings-engineer.svg` replaces `john.svg` in the Settings header (72 x 72). Same 512 viewBox, same `translate(0,-2)` on the root group, transparent background, all `john.svg` parts with the `engineer-` prefix. Mood is content: caps (0, 3, 1), upper lids (-32, -32, -4), lower lids open, brows at rest, small smile.

| extra part | ids | where |
|---|---|---|
| hard hat | `engineer-helmet` > `-dome`, `-ridge`, `-shine`, `-brim` | inside `engineer-john`, after `mouth`, origin (256, 96); the brim rests on the brow tops and hides most of the cable |
| wrench | `engineer-wrench` > `-handle`, `-handle-shade`, `-hole`, `-head` | inside `engineer-john`, last, origin = handle foot (86, 444), rotated -10; leans on the left grip |

Colours: hat `#FFC531` with `#E59F12` ridge and brim (John's button colours), wrench steel `#B4BACE` with `#7F86A3` shade (new).

## Tone tints

Proposal for tinting John everywhere by the chosen tone: swap the two shell colours and leave every other colour alone. The lids are shell-coloured, so replace both hexes in every element (shell, lids, lowlids, brows, rims, d-pad, cable, mouth shadow).

| tone | shell `#FF5B3A` becomes | shade `#D43D22` becomes | effect |
|---|---|---|---|
| Gentle | `#FF8468` | `#E25C48` | lighter, a touch pinker |
| Honest | `#FF5B3A` | `#D43D22` | unchanged |
| Savage | `#EE3D2A` | `#BC2618` | redder, darker |

Previews in `tint/`: `john-<tone>-256-<light|dark>.png`, `expressions-<tone>-1024-<light|dark>.png` (the seven-expression sheet at half size) and `compare-<light|dark>.png` (Gentle, Honest, Savage side by side). They are `john.svg` and `expressions.svg` from the app with only those two hexes replaced.

The Savage picker portrait uses a hotter red (`#EA2A1F`) than the Savage tint on purpose: the portrait is the caricature, the tint is the everyday version.

## Previews

`john-tone-<tone>-<64|256>-<light|dark>.png` and `john-settings-engineer-<72|256>-<light|dark>.png`, rendered from the SVGs with headless Edge.
