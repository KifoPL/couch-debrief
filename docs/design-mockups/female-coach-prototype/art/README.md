# Coach variants: she and they

Three coaches share one drawing. **he** is John exactly as shipped (`src/CouchDebrief.App/Assets/john/`, no new files). **she** and **they** are John's art with one small added part each. Nothing else moves: same geometry, pivots, ids, palette and node counts as `docs/john-expressions.md`, so the rig, the clips and `JohnTint` keep working.

| coach | folder | the one change |
|---|---|---|
| he | (existing John assets) | none |
| she | `she/` | eyelashes on the upper eyelids: `lash-left`, `lash-right` |
| they | `they/` | freckles on both cheeks: `freckles-left`, `freckles-right` (recommended option A) |
| they, alternatives | `they/options/` | B brow slit, C plaster; base pose and icons only, for choosing |

No name is baked in anywhere. File names use `she` / `they` where John's use `john`; the root group id stays `john` in every file so the sets are drop-in.

## Files (same list in `she/` and `they/`, 28 SVGs each)

| file | mirrors | viewBox | shown at |
|---|---|---|---|
| `<coach>.svg` | `john.svg` | 512 x 512 | base pose (smug) |
| `expressions.svg` | `expressions.svg` | 2048 x 1024 | the 7 expressions: smug, unimpressed, watching, blink, proud, asleep, shocked |
| `<coach>-couch.svg` | `john-couch.svg` | 512 x 512 | couch scene |
| `header.svg` | `header.svg` | 1200 x 240 | dashboard header |
| `footer.svg` | `footer.svg` | 1200 x 96 | footer strip |
| `<coach>-icon-256.svg` | `john-icon-256.svg` | 256 x 256 | app / window icon, vector |
| `<coach>-icon-32.svg`, `<coach>-icon-16.svg` | `john-icon-32/16.svg` | 32, 16 | pixel grids, render at exactly 32 and 16 |
| `tray/<coach>-tray-<face>-32.svg`, `-16.svg` | `tray/john-tray-*` | 32, 16 | 8 tray faces: asleep, notes, proud, roast, shocked, smug, unimpressed, watching |
| `<coach>-settings-engineer.svg` | `john-settings-engineer.svg` | 512 x 512 | Settings header, 72 px |
| `<coach>-tone-gentle/honest/savage.svg` | `john-tone-*.svg` | 512 x 512 | tone rows, 64 px |

`they/options/`: `they-<option>.svg`, `they-<option>-icon-256.svg`, `-icon-32.svg`, `-icon-16.svg` for `freckles`, `brow-slit`, `plaster`, plus `options-sheet-light.png` / `options-sheet-dark.png` (all three side by side: base pose, 48, 32, 16 px and zoomed pixel icons).

`png/` in each folder holds the renders on light (`#FFF9F2`) and dark (`#1D1B38`): each piece at its in-app size and at 256 px (`-256-zoom` = the 16/32 px grid enlarged with nearest neighbour; banners at native size and half size).

## she: eyelashes

One extra path per eye, **drawn last inside the stick group, after the rim** (order: well, cap, lid, lowlid, lidline, rim, lash). Id `lash-left` / `lash-right`, prefixed like every other part (`smug-lash-left`, `gentle-lash-left`, `engineer-lash-left`). Ink `#1D1B38`, stroke 6, round caps, no fill. Not tinted.

Always three lashes on the outer half of the eye, so the node count is fixed: `(M + Q) x 3`. They ride the upper lid edge, so they can be generated from the lid triplet like the lids are (stick-local, R = 54, `s` = -1 for the left eye, +1 for the right):

```
for (X, deg, L) in (20, 8, 17), (34, 30, 20), (47, 52, 18):
  bx   = s * X
  by   = y of the upper lid edge (the lidline cubic) at x = bx;
         where the lid does not reach that far out (|bx| beyond the lid's end): by = -sqrt(R^2 - bx^2), the edge of the well
         (same value where the two meet, so it lerps without a jump)
  ctrl = (bx + s*sin(0.3*deg)*0.55*L, by - cos(0.3*deg)*0.55*L)
  tip  = (bx + s*sin(deg)*L,          by - cos(deg)*L)
  d   += M bx,by Q ctrl tip
```

So with the eye wide open (watching, shocked, proud) the lashes sit on the top-outer edge of the well and cross the rim; with the lid down they sit on the lash line, and on a closed eye (blink, asleep, the Gentle arcs) they stand up from the closed line. Base pose example, left eye: `M-20,-11.6 Q-20.4,-20.9 -22.4,-28.4 M-34,-12.5 Q-35.7,-23.3 -44,-29.8 M-47,-12.9 Q-49.7,-22.5 -61.2,-24`.

The longest lash ends about 8 units outside the rim, on flat shell; nothing else is drawn there.

Pixel icons: an extra group `lash` (ink) at the end of the `john` group. 32 px: two 2-pixel diagonal ticks per eye at the outer end of the lid row (on open eyes: on the top-outer rim). 16 px: one ink pixel per eye, diagonally up and out from the outer end of the rim.

## they: freckles (option A, drawn in full)

Two static groups, siblings **between `body` (and the Gentle blush) and `stick-left`**: `freckles-left`, `freckles-right`, each three circles r 5.5 in the shade colour (`#D43D22`; the tone portraits use their own shade, so `JohnTint` recolours them with the shell). 512 frame:

| group | centres |
|---|---|
| `freckles-left` | (136, 282), (154, 291), (172, 282) |
| `freckles-right` | (340, 282), (358, 291), (376, 282) |

They sit below the 120 x 120 lid boxes, clear of the d-pad, the buttons, every mouth and the dimple, and never animate (they move with the body only).

Pixel icons: an extra group `freckles` (shade) at the end of the `john` group. 32 px: two pixels per cheek on row 21 (the notes face moves the left pair up, above the notepad). 16 px: two pixels per cheek on rows 8 and 9 (one row lower on the asleep face, under the closed eyes).

## they: the other two options (`they/options/`)

| option | change | parts |
|---|---|---|
| B brow slit | a slanted gap through the right brow | `brow-right` becomes two subpaths: `M-46,-13 C-46,-21 -40,-26 -32,-26 L10,-26 L2,20 L-46,20 Z M22,-26 L32,-26 C40,-26 46,-21 46,-13 L46,20 L14,20 Z`; pixel icons drop one column of the right brow |
| C plaster | a small sticking plaster on the left cheek | `plaster` > `plaster-shadow`, `plaster-strip` (cream `#FFF9F2`), `plaster-pad`, at `translate(154,297) rotate(-18)`, before `stick-left`; pixel group `plaster` |

A is recommended: it is a face detail like the lashes, static, follows the tone tint, needs no change to any animated part, and stays out of the way of every expression. B changes an animated part (the brow) and is only visible where the brow shows above the shell. C reads best at 16 px but looks like an injury and adds a cream shape that competes with the eyes.

## Palette

Unchanged from `docs/john-expressions.md`. Lashes use ink `#1D1B38`, freckles use shade `#D43D22` (or the file's own shade in the tone portraits), the plaster uses cream `#FFF9F2` with shade details.

## Small sizes

- she, 16 px: the lashes are one ink pixel per eye. Visible when you know to look, but the 16 px tray icon is close to John's.
- they, 16 px: the freckles are two shade pixels per cheek, low contrast on the shell; also close to John's at that size.
- From 32 px up both read clearly. In the footer (John at 0.25) the lashes are about 1.5 px thick and still read; the freckles are faint there.
- Not drawn: the `.ico` (raster) and the animated rig. The rig needs the lash rule above (per frame, from the lid numbers) or the freckle circles added to its body.
