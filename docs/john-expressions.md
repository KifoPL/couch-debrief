# John Debrief v3 - expression parts

John is a whole gamepad seen from the front. The two thumbsticks are his eyes, the mouth floats on the shell (it has a flat offset shadow, `mouth-shadow`, so it reads as hovering), the shoulder buttons are his brows.

## Coordinate frame

- All parts are authored in the 512x512 frame of `john.svg` (y down). `left`/`right` mean the viewer's left/right.
- Every scene reuses the same `john` group with one transform on it, so the values below apply everywhere except the two pixel icons (16/32), which are static rect grids.
- `expressions.svg` has viewBox 2048x1024: seven 512 cells, ids prefixed with the expression name (`smug-cap-left`, ...), each cell is `john.svg` geometry translated by (col*512, row*512).

## Structure and pivots

| id | what | pivot / origin (512 frame) |
|---|---|---|
| `john` | whole character | body centre (256, 262); bottom of grips y=424 (use for squash or lounge tilt) |
| `cable` | tail cable, stroke only | root (256, 126) |
| `brow-left`, `brow-right` | shoulder buttons, drawn BEHIND `body` (so they are siblings of the sticks, not children: exception to the brief) | (186, 117), (326, 117); transform = translate(pivot + dx,dy) rotate(deg) |
| `body` | `shell` + `dpad` + `button-a`, `button-b` | static |
| `stick-left`, `stick-right` | groups translated to the stick centre; children are in stick-local coords | (186, 206), (326, 206) |
| `well-*` | white disc r=54 | stick centre |
| `cap-*` | stick cap = iris r=27 + dish r=16 + highlight; transform = translate(dx,dy) scale(s) | stick centre; keep hypot(dx,dy) <= 23 at scale 1 |
| `lid-*` | upper lid, body-coloured fill on top of the cap | stick-local |
| `lowlid-*` | lower lid / cheek, body-coloured fill (extra part, used by blink, proud, asleep) | stick-local |
| `lidline-*` | ink lash line along the upper lid edge | stick-local |
| `rim-*` | darker ring drawn last; hides lid edges, never animates | stick centre |
| `mouth` | group translated to (256, 300); children `mouth-shadow`, `mouth-dimple`, `mouth-shape`, `mouth-teeth` in mouth-local coords | (256, 300) |
| `couch` | in `john-couch.svg`, `header.svg`; children `couch-back`, `couch-seat`, `couch-arm-left/right` | origin = floor centre |

Draw order inside `john`: cable, brows, body, stick-left, stick-right, mouth. Inside a stick: well, cap, lid, lowlid, lidline, rim.

## Lid model (so you can generate lids instead of storing paths)

Each lid edge is one cubic from the right end to the left end of the well, given by three numbers `(yl, yr, sag)`: edge height at the left end, at the right end, and the control-point offset (positive bows down). With R=54:

```
xl = -sqrt(R^2 - yl^2)   xr = sqrt(R^2 - yr^2)        (clamp y to [-R, R])
c1 = (0.4*xr, yr+sag)    c2 = (0.4*xl, yl+sag)
lid     = M-60,-60 L60,-60 L60,yr Lxr,yr C c1 c2 xl,yl L-60,yl Z
lowlid  = M-60,60  L60,60  L60,yr Lxr,yr C c1 c2 xl,yl L-60,yl Z
lidline = M xr,yr C c1 c2 xl,yl      (stroke #1D1B38, width 7, round caps)
```

Lerp `(yl, yr, sag)` and rebuild, or lerp the path numbers directly: both give the same node count (lid/lowlid: M + 3L + C + L + Z; lidline: M + C). The lids are body-coloured rectangles that spill outside the well onto the shell, which is invisible because the shell is flat `#FF5B3A` there; do not put anything else under the 120x120 box around each stick.

## Values per expression

cap = (dx, dy, scale). upper/lower = (yl, yr, sag). brow = (dx, dy, rotation deg). Upper -60 = fully open, lower 60 = fully open.

| expression | eye | cap | upper lid | lower lid | brow |
|---|---|---|---|---|---|
| smug | left | (10, 9, 1) | (-13, -7, 0) | (60, 60, 0) | (0, 0, 0) |
| smug | right | (10, 9, 1) | (3, -5, 0) | (60, 60, 0) | (0, -9, -5) |
| unimpressed | left | (0, 6, 1) | (-2, -2, 0) | (60, 60, 0) | (0, 5, 0) |
| unimpressed | right | (0, 6, 1) | (-2, -2, 0) | (60, 60, 0) | (0, 5, 0) |
| watching | left | (19, -3, 1) | (-44, -44, 0) | (60, 60, 0) | (0, -4, 0) |
| watching | right | (19, -3, 1) | (-44, -44, 0) | (60, 60, 0) | (0, -4, 0) |
| blink | left | (9, 5, 1) | (10, 10, 10) | (10, 10, 10) | (0, 2, 0) |
| blink | right | (9, 5, 1) | (10, 10, 10) | (10, 10, 10) | (0, 2, 0) |
| proud | left | (0, -8, 1) | (-40, -40, -6) | (14, 14, -26) | (0, -8, 4) |
| proud | right | (0, -8, 1) | (-40, -40, -6) | (14, 14, -26) | (0, -8, -4) |
| asleep | left | (0, 10, 1) | (6, 6, 14) | (6, 6, 14) | (0, 7, -4) |
| asleep | right | (0, 10, 1) | (6, 6, 14) | (6, 6, 14) | (0, 7, 4) |
| shocked | left | (0, -2, 0.62) | (-58, -58, 0) | (60, 60, 0) | (0, -14, 6) |
| shocked | right | (0, -2, 0.62) | (-58, -58, 0) | (60, 60, 0) | (0, -14, -6) |

## Mouth paths (mouth-local, origin = mouth pivot)

`mouth-shape` is always `M + 4 C + Z` (anchors in the order left corner, top, right corner, bottom), fill and 8px round-join stroke in ink. `mouth-shadow` uses the same `d`, translated (0, 9), in the shade colour. `mouth-teeth` is also `M + 4 C + Z`; it is collapsed to the point 0,0 except in `proud`. `mouth-dimple` is a fixed stroke; only its `stroke-opacity` changes.

| expression | mouth-shape d | dimple opacity | teeth |
|---|---|---|---|
| smug | `M-42,0 C-26,8 -4,12 8,10 C22,8 36,-4 46,-20 C40,2 26,19 6,20 C-12,21 -32,13 -42,0 Z` | 1 | collapsed |
| unimpressed | `M-30,-1 C-21,-0.7 -12.6,0 0,0 C12.6,0 21,2.1 30,3 C21,3.3 12.6,4 0,4 C-12.6,4 -21,0.5 -30,-1 Z` | 0 | collapsed |
| watching | `M-7,2 C-7,-2.4 -2.1,-6 4,-6 C10.1,-6 15,-2.4 15,2 C15,6.4 10.1,10 4,10 C-2.1,10 -7,6.4 -7,2 Z` | 0 | collapsed |
| blink | `M-42,0 C-26,8 -4,12 8,10 C22,8 36,-4 46,-20 C40,2 26,19 6,20 C-12,21 -32,13 -42,0 Z` | 1 | collapsed |
| proud | `M-50,-14 C-30,-10 -14,-9 0,-9 C14,-9 30,-10 50,-14 C46,14 26,32 0,32 C-26,32 -46,14 -50,-14 Z` | 0 | `M-44,-10 C-28,-7 -14,-6 0,-6 C14,-6 28,-7 44,-10 C40,0 22,6 0,6 C-22,6 -40,0 -44,-10 Z` |
| asleep | `M-9,4 C-9,-1.5 -5,-6 0,-6 C5,-6 9,-1.5 9,4 C9,9.5 5,14 0,14 C-5,14 -9,9.5 -9,4 Z` | 0 | collapsed |
| shocked | `M-19,6 C-19,-7.8 -10.5,-19 0,-19 C10.5,-19 19,-7.8 19,6 C19,19.8 10.5,31 0,31 C-10.5,31 -19,19.8 -19,6 Z` | 0 | collapsed |

## Generated lid paths (for reference)

| expression | eye | lid d | lowlid d | lidline d |
|---|---|---|---|---|
| smug | left | `M-60,-60 L60,-60 L60,-7 L53.5,-7 C21.4,-7 -21,-13 -52.4,-13 L-60,-13 Z` | `M-60,60 L60,60 L60,60 L0,60 C0,60 0,60 0,60 L-60,60 Z` | `M53.5,-7 C21.4,-7 -21,-13 -52.4,-13` |
| smug | right | `M-60,-60 L60,-60 L60,-5 L53.8,-5 C21.5,-5 -21.6,3 -53.9,3 L-60,3 Z` | `M-60,60 L60,60 L60,60 L0,60 C0,60 0,60 0,60 L-60,60 Z` | `M53.8,-5 C21.5,-5 -21.6,3 -53.9,3` |
| unimpressed | left | `M-60,-60 L60,-60 L60,-2 L54,-2 C21.6,-2 -21.6,-2 -54,-2 L-60,-2 Z` | `M-60,60 L60,60 L60,60 L0,60 C0,60 0,60 0,60 L-60,60 Z` | `M54,-2 C21.6,-2 -21.6,-2 -54,-2` |
| unimpressed | right | `M-60,-60 L60,-60 L60,-2 L54,-2 C21.6,-2 -21.6,-2 -54,-2 L-60,-2 Z` | `M-60,60 L60,60 L60,60 L0,60 C0,60 0,60 0,60 L-60,60 Z` | `M54,-2 C21.6,-2 -21.6,-2 -54,-2` |
| watching | left | `M-60,-60 L60,-60 L60,-44 L31.3,-44 C12.5,-44 -12.5,-44 -31.3,-44 L-60,-44 Z` | `M-60,60 L60,60 L60,60 L0,60 C0,60 0,60 0,60 L-60,60 Z` | `M31.3,-44 C12.5,-44 -12.5,-44 -31.3,-44` |
| watching | right | `M-60,-60 L60,-60 L60,-44 L31.3,-44 C12.5,-44 -12.5,-44 -31.3,-44 L-60,-44 Z` | `M-60,60 L60,60 L60,60 L0,60 C0,60 0,60 0,60 L-60,60 Z` | `M31.3,-44 C12.5,-44 -12.5,-44 -31.3,-44` |
| blink | left | `M-60,-60 L60,-60 L60,10 L53.1,10 C21.2,20 -21.2,20 -53.1,10 L-60,10 Z` | `M-60,60 L60,60 L60,10 L53.1,10 C21.2,20 -21.2,20 -53.1,10 L-60,10 Z` | `M53.1,10 C21.2,20 -21.2,20 -53.1,10` |
| blink | right | `M-60,-60 L60,-60 L60,10 L53.1,10 C21.2,20 -21.2,20 -53.1,10 L-60,10 Z` | `M-60,60 L60,60 L60,10 L53.1,10 C21.2,20 -21.2,20 -53.1,10 L-60,10 Z` | `M53.1,10 C21.2,20 -21.2,20 -53.1,10` |
| proud | left | `M-60,-60 L60,-60 L60,-40 L36.3,-40 C14.5,-46 -14.5,-46 -36.3,-40 L-60,-40 Z` | `M-60,60 L60,60 L60,14 L52.2,14 C20.9,-12 -20.9,-12 -52.2,14 L-60,14 Z` | `M36.3,-40 C14.5,-46 -14.5,-46 -36.3,-40` |
| proud | right | `M-60,-60 L60,-60 L60,-40 L36.3,-40 C14.5,-46 -14.5,-46 -36.3,-40 L-60,-40 Z` | `M-60,60 L60,60 L60,14 L52.2,14 C20.9,-12 -20.9,-12 -52.2,14 L-60,14 Z` | `M36.3,-40 C14.5,-46 -14.5,-46 -36.3,-40` |
| asleep | left | `M-60,-60 L60,-60 L60,6 L53.7,6 C21.5,20 -21.5,20 -53.7,6 L-60,6 Z` | `M-60,60 L60,60 L60,6 L53.7,6 C21.5,20 -21.5,20 -53.7,6 L-60,6 Z` | `M53.7,6 C21.5,20 -21.5,20 -53.7,6` |
| asleep | right | `M-60,-60 L60,-60 L60,6 L53.7,6 C21.5,20 -21.5,20 -53.7,6 L-60,6 Z` | `M-60,60 L60,60 L60,6 L53.7,6 C21.5,20 -21.5,20 -53.7,6 L-60,6 Z` | `M53.7,6 C21.5,20 -21.5,20 -53.7,6` |
| shocked | left | `M-60,-60 L60,-60 L60,-58 L0,-58 C0,-58 0,-58 0,-58 L-60,-58 Z` | `M-60,60 L60,60 L60,60 L0,60 C0,60 0,60 0,60 L-60,60 Z` | `M0,-58 C0,-58 0,-58 0,-58` |
| shocked | right | `M-60,-60 L60,-60 L60,-58 L0,-58 C0,-58 0,-58 0,-58 L-60,-58 Z` | `M-60,60 L60,60 L60,60 L0,60 C0,60 0,60 0,60 L-60,60 Z` | `M0,-58 C0,-58 0,-58 0,-58` |

## Node-count notes and exceptions

- All parts keep the same node count in every expression, so every transition can be a straight lerp of numbers.
- `blink` = `smug` with both lids meeting at y=10 (mouth unchanged); good for a 2-3 frame blink from any pose by lerping only the lid triplets.
- `shocked` is the only pose that scales the caps (0.62).
- `mouth-teeth` collapses to a point rather than disappearing; lerping into `proud` grows it from the mouth centre. Snap its opacity if that looks odd.
- `mouth-dimple` only fades (opacity 1 in smug/blink, 0 elsewhere).
- When the upper lid is fully open the lidline shrinks to a short dash hidden under the rim.
- Suggested idle: mouth group bobs +-3px in y, out of phase with the body, to sell the floating mouth; `asleep` can slowly bob the whole `john` group and droop the brows.

## Palette

| role | hex |
|---|---|
| shell | #FF5B3A |
| shade (rims, brows, d-pad, cable, mouth shadow) | #D43D22 |
| ink (caps, lash line, mouth) | #1D1B38 |
| cap dish | #3B3866 |
| well / teeth / highlight | #FFF9F2 |
| buttons, cushion, ball | #FFC531 (detail #E59F12) |
| couch seat / back / feet | #2E9CA3 / #1F7781 / #175A63 |

## Icons

`john-icon-256.svg` is the vector art. `john-icon-32.svg` and `john-icon-16.svg` are hand-placed 1px rect grids (a few 50%-opacity corner pixels); render them at exactly 32 and 16 px, never scaled. The shell colour holds on both light and dark taskbars, so there are no `-dark` variants.

## Coach tone tints

The coach tone (Settings) recolours John wherever he appears in the app windows: the animated dashboard John (`JohnRig` draws shell and shade in the tone's two hexes) and the Settings header engineer. `JohnTint` swaps the two shell hexes in the SVG markup before it renders, so every element that uses them (shell, lids, lowlids, brows, rims, d-pad, cable, mouth shadow) follows. Every other colour stays. The tone portraits below keep their own drawn colours; the tray and window icons are not tinted.

| tone | shell `#FF5B3A` becomes | shade `#D43D22` becomes | effect |
|---|---|---|---|
| Gentle | `#FF8468` | `#E25C48` | lighter, a touch pinker |
| Honest | `#FF5B3A` | `#D43D22` | unchanged (the drawn look) |
| Savage | `#EE3D2A` | `#BC2618` | redder, darker |

## Coach tone portraits

`john-tone-gentle.svg`, `john-tone-honest.svg`, `john-tone-savage.svg`: bust portraits for the three tone rows in Settings (64 px), no couch. Same 512 viewBox, everything clipped to a rounded tile (`<tone>-clip`, rx 116) filled by `<tone>-bg`; `<tone>-john` is the `john.svg` geometry with `translate(256,256) scale(1.25) translate(-256,-243)`. Ids follow the parts above, prefixed with the tone.

| tone | face | extra parts |
|---|---|---|
| Gentle (adoring) | eyes closed in happy arcs, soft smile; shell `#FF8468` / `#E25C48` on a `#FFD6DE` tile | `gentle-blush-left/right` (`#FFB3C6`), `gentle-hearts` > `gentle-heart-1/2/3` (`#E3122F`, cream outline) |
| Honest (scrutinising) | right cap enlarged behind a gold monocle, left brow raised, flat mouth; `#2E9CA3` tile | `honest-monocle` > `-cord`, `-glass`, `-glint`, `-frame`, `-frame-detail`, `-loop` |
| Savage (furious) | slanted angry lids and brows, snarl; hotter shell `#EA2A1F` / `#A31612` on a `#4A0F1B` tile | `savage-censor` > `-shadow`, `-bar`, `-symbols` (stroked `# $ % !`), `savage-anger` |

| tone | eye | cap | upper lid | lower lid | lidline width | brow |
|---|---|---|---|---|---|---|
| gentle | both | (0, 4, 1) | (10, 10, -34) | (10, 10, -34) | 13 | (0, -8, +5 left / -5 right) |
| honest | left | (10, 0, 1) | (-46, -40, 0) | (60, 60, 0) | 7 | (0, -16, 8) |
| honest | right | (-4, 3, 1.16) | (-26, -34, 0) | (47, 47, -6) | 9 | (0, 6, -3) |
| savage | left | (8, 8, 0.82) | (-40, 4, 0) | (44, 44, -6) | 12 | (0, -4, 14) |
| savage | right | (-8, 8, 0.82) | (4, -40, 0) | (44, 44, -6) | 12 | (0, -4, -14) |

The Savage portrait is hotter than the Savage tint on purpose: the portrait is the caricature, the tint is the everyday version.

## Animation rig (dashboard header)

The dashboard header John is animated, not a set of SVGs: `src/CouchDebrief.App/John/` ports the rig and clips of the issue #12 prototype (`john-anim.html`, `clips.json`; prototypes are not kept in the repo, the approved GIFs the tests compare against are in `tests/CouchDebrief.Tests/Fixtures/john-gifs/`). `JohnRig` draws this document's parts every frame from numbers (lids with the lid model above, mouths from the 26 mouth numbers plus 26 teeth numbers and the dimple opacity), on the couch scene of `john-couch.svg`. Stage: viewBox `-42 40 596 447` (4:3, 168 x 126 in the header); John sits at `translate(226,262) rotate(-7) scale(0.66) translate(-256,-262)`, so every John part below is still in the 512 frame.

New parts on top of the ones above (draw order: `couch`, `cushion-pivot`, `seat-shadow`, `john` > `john-pivot` > `cable`, brows, `body`, sticks, `mouth`, `prop-notepad` > `prop-pen`, `hand-left`, `hand-right`; then `zzz`):

| part | pivot | what moves it |
|---|---|---|
| `john-pivot` | bottom of the grips (256, 424) | body x, y, rotation, squash and stretch (scaleY = 1 + sq, scaleX = 1 - 0.55 sq), puff |
| `hand-left`, `hand-right` > `-shadow`, `-shape`, `-crease` | centre of the mitt; the right hand is the left one mirrored | x, y, deg, scale; at rest inside the grips at scale 0, so idle John has no hands. Shell fill, shade outline (5), flat shade shadow 8 below, like the mouth. In `notes` they ride the props (left on the pad corner, right on the pencil) |
| `prop-notepad` > `-cover`, `-page`, `-line-1..3`, `-rings`; `prop-pen` (child of the pad, origin at the nib tip) | pad centre | x, y, deg, scale; the three lines reveal left to right as he writes |
| `couch` (`couch-seat`), `cushion-pivot`, `seat-shadow` | seat top edge; pillow centre (378, 330) | the seat dips under him, the pillow hops, the shadow narrows and fades while he is in the air |
| `z-1..3` | glyph centre, stage coordinates | x, y, scale, opacity, deg; teal `#2E9CA3`, stroke 8, round caps; drift up while he sleeps |

The cable tip, the face and mouth drag and the cursor-following caps are springs (see the anim README); the caps follow the cursor up to the rim (radius 23) and go cross-eyed when it is between them. Extra lid, brow and mouth shapes (`alert`, `wide`, `heavy`, `happyShut`, `squint`, `sly`, `skeptic`, `flat`; `up`, `angry`, `oneUp`, `worry`; `laughOpen`, `laughShut`, `smirk`, `chuckle`, `softSmile`, `yawn`, `tense`, `concentrate`, `sleepFlat`) keep this document's node counts; their numbers are inlined in `clips.json`. Props keep their own colours (the pencil eraser stays `#D43D22`); everything in shell and shade follows the tone. The tray keeps the hand-pixelled 16 and 32 px icons per face (`Assets/john/tray/`), swapped on state changes and never tinted.

## Settings header: engineer John

`john-settings-engineer.svg` replaces `john.svg` in the Settings header (72 x 72), because Settings is the tinkering screen. Same frame as `john.svg`, ids prefixed `engineer-`, tinted by the tone being picked. Content mood: caps (0, 3, 1), upper lids (-32, -32, -4), lower lids open, brows at rest, small smile.

| extra part | ids | where |
|---|---|---|
| hard hat | `engineer-helmet` > `-dome`, `-ridge`, `-shine`, `-brim` | after `mouth`, origin (256, 96); `#FFC531` with `#E59F12` ridge and brim |
| wrench | `engineer-wrench` > `-handle`, `-handle-shade`, `-hole`, `-head` | last, origin = handle foot (86, 444), rotated -10; steel `#B4BACE`, shade `#7F86A3` |

## Coach variants: Jane (she) and Jules (they)

The player picks the coach in Settings. All three are this drawing with one added part each; nothing else moves (same geometry, pivots, ids, palette and node counts), so the rig, the clips and the tone tint work for every coach. Jane and Jules have their own copies of the app's John files with the same names in `Assets/john/she/` and `Assets/john/they/` (base pose, couch, engineer, tone portraits, icons, `tray/`); a file a coach lacks falls back to John's (`CoachArt`). Default first names and pronouns live in `Coaches` (`CouchDebrief.Core`).

| coach | added part | ids |
|---|---|---|
| John (he/him) | none | |
| Jane (she/her) | three eyelashes per eye on the outer half of the upper lid | `lash-left`, `lash-right` (prefixed like every part: `smug-lash-left`, `engineer-lash-left`) |
| Jules (they/them) | three freckles per cheek | `freckles-left`, `freckles-right` |

**Lashes**: one path per eye, drawn last inside the stick group, after the rim. Ink `#1D1B38`, stroke 6, round caps, never tinted. Generated from the upper lid triplet like the lids (stick-local, R = 54, `s` = -1 left eye, +1 right eye):

```
for (X, deg, L) in (20, 8, 17), (34, 30, 20), (47, 52, 18):
  bx   = s * X
  by   = y of the upper lid edge (the lidline cubic) at x = bx;
         past the lid's end: max(-sqrt(R^2 - bx^2), the lid's end height)   (the well's top edge, or the lid where it covers the well)
  ctrl = (bx + s*sin(0.3*deg)*0.55*L, by - cos(0.3*deg)*0.55*L)
  tip  = (bx + s*sin(deg)*L,          by - cos(deg)*L)
  d   += M bx,by Q ctrl tip
```

`JohnRig` applies it every frame to the animated lid (gaze and blink included), so the lashes ride every clip. Pixel icons: an ink `lash` group at the end of `john` (32 px: two 2-pixel ticks per eye; 16 px: one pixel per eye).

**Freckles**: two static groups between `body` (and the Gentle blush) and `stick-left`, three circles r 5.5 each in the shade colour, so the tone tint recolours them. 512 frame centres: left (136, 282), (154, 291), (172, 282); right (340, 282), (358, 291), (376, 282). They move with the body only. Pixel icons: a shade `freckles` group at the end of `john` (32 px: two pixels per cheek on row 21; 16 px: two per cheek on rows 8 and 9).

`header.svg` and `footer.svg` exist for John only and are website and README art; the app has no footer.
