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

## The face in the save reminder band

`john-face.svg`: a bust portrait without the couch, 108 px in the band. Same 512 viewBox, everything clipped to a rounded tile (rx 116). John looks through a gold monocle on a `#2E9CA3` tile: right cap enlarged, left brow raised, flat mouth; `honest-john` is the `john.svg` geometry with `translate(256,256) scale(1.25) translate(-256,-243)`, and the monocle is `honest-monocle` > `-cord`, `-glass`, `-glint`, `-frame`, `-frame-detail`, `-loop`.

| eye | cap | upper lid | lower lid | lidline width | brow |
|---|---|---|---|---|---|
| left | (10, 0, 1) | (-46, -40, 0) | (60, 60, 0) | 7 | (0, -16, 8) |
| right | (-4, 3, 1.16) | (-26, -34, 0) | (47, 47, -6) | 9 | (0, 6, -3) |

## Animation rig

John beside the conversation is animated, not a set of SVGs, and so is every other coach: `src/CouchDebrief.App/John/` ports the rig and clips of the issue #12 prototype (`john-anim.html`, `clips.json`; prototypes are not kept in the repo, the approved GIFs the tests compare against are in `tests/CouchDebrief.Tests/Fixtures/john-gifs/`). `JohnRig` draws this document's parts every frame from numbers (lids with the lid model above, mouths from the 26 mouth numbers plus 26 teeth numbers and the dimple opacity), on the couch scene of `john-couch.svg`. Stage: viewBox `-42 40 596 447` (4:3, 168 x 126 beside the conversation); John sits at `translate(226,262) rotate(-7) scale(0.66) translate(-256,-262)`, so every John part below is still in the 512 frame.

New parts on top of the ones above (draw order: `couch`, `cushion-pivot`, `seat-shadow`, `john` > `john-pivot` > `cable`, brows, `body`, sticks, `mouth`, `prop-notepad` > `prop-pen`, `hand-left`, `hand-right`; then `zzz`):

| part | pivot | what moves it |
|---|---|---|
| `john-pivot` | bottom of the grips (256, 424) | body x, y, rotation, squash and stretch (scaleY = 1 + sq, scaleX = 1 - 0.55 sq), puff |
| `hand-left`, `hand-right` > `-shadow`, `-shape`, `-crease` | centre of the mitt; the right hand is the left one mirrored | x, y, deg, scale; at rest inside the grips at scale 0, so idle John has no hands. Shell fill, shade outline (5), flat shade shadow 8 below, like the mouth. In `notes` they ride the props (left on the pad corner, right on the pencil) |
| `prop-notepad` > `-cover`, `-page`, `-line-1..3`, `-rings`; `prop-pen` (child of the pad, origin at the nib tip) | pad centre | x, y, deg, scale; the three lines reveal left to right as he writes |
| `couch` (`couch-seat`), `cushion-pivot`, `seat-shadow` | seat top edge; pillow centre (378, 330) | the seat dips under him, the pillow hops, the shadow narrows and fades while he is in the air |
| `z-1..3` | glyph centre, stage coordinates | x, y, scale, opacity, deg; teal `#2E9CA3`, stroke 8, round caps; drift up while he sleeps |

The cable tip, the face and mouth drag and the cursor-following caps are springs (see the anim README); the caps follow the cursor up to the rim (radius 23) and go cross-eyed when it is between them. Extra lid, brow and mouth shapes (`alert`, `wide`, `heavy`, `happyShut`, `squint`, `sly`, `skeptic`, `flat`; `up`, `angry`, `oneUp`, `worry`; `laughOpen`, `laughShut`, `smirk`, `chuckle`, `softSmile`, `yawn`, `tense`, `concentrate`, `sleepFlat`) keep this document's node counts; their numbers are inlined in `clips.json`. Props keep their own colours (the pencil eraser stays `#D43D22`); everything in shell and shade follows the coach. The tray keeps the hand-pixelled 16 and 32 px icons per face (`Assets/john/tray/`), swapped on state changes.

## The six coaches

The player picks the coach in Settings. All six use this frame, these pivots and one rig (`JohnRig`). What differs is data: `Assets/john/anim/<coach>.json` holds the look and the clips of a coach, John's clips are in `clips.json`. `CoachLook` reads the look; `JohnClips.Of(coach)` gives both. Names, pronouns and the words on the tiles are in `Coaches` (`CouchDebrief.Core`).

| coach | shell | parts of their own |
|---|---|---|
| John | `#FF5B3A` | none |
| Marzipan | pink | a heart on the end of the cable, a heart for the d-pad, blush |
| Jason | green | ear defenders, heavy lids; music notes |
| Vanessa | purple | blond curls instead of the cable, lashes, pink lids, lips, a beauty spot, long nails |
| Yuki | ice blue | two ponytails that swing with the cable's spring, tall eyes with a flick, blush lines |
| Tm8 | dark red | horns, a tail with an arrow, a sharp shell with an outline, yellow wells, fangs, a flame on the finger |

The look in the file:

| key | what |
|---|---|
| `shell`, `shade`, `lid`, `ink`, `well`, `line`, `lineW`, `outline`, `mouthLine`, `mouthShadow`, `lips` | colours and pens |
| `body`, `brow`, `cable`, `cableW` | the shapes; `cableW` 0 hides the cable |
| `rest`, `lidRest`, `capMax` | where the eyes rest and how far a cap may go |
| `back`, `tailL`, `tailR`, `tip`, `details`, `cap`, `front`, `finger`, `nails`, `thumb` | drawings the rig puts on the body, in draw order from the back |
| `hat`, `tool`, `torch` | the hard hat and the tool, only in the portrait over the section list in Settings |
| `fx` | small effects a clip can place: heart, spark, puff, note, flame |

**Clips.** Each coach has its own `win`, `laugh`, `loss` and `idle` clip. `watching`, `notes`, `doze`, `sleep` and `wake` are John's, on each coach's rig. A clip's `hold` is the time of the still picture that stands for it when nothing may move. A clip's `fx` lists effects with a start, a length and a place in stage units; a place `tip` follows the right hand's finger.

**Scenes.** `Couch` is the conversation. `Tile` shows the coach upright and bigger, without the couch, for the tiles in Settings. `Crew` is `Tile` with the hat and the tool, for the portrait in Settings.

**Still pictures.** Every coach has John's file names in `Assets/john/<coach>/`: `john.svg`, `john-couch.svg`, `john-face.svg`, `john-icon-{16,32,256}.svg` and `tray/john-tray-<mood>-{16,32}.svg` for the eight moods. A file a coach lacks falls back to John's (`CoachArt`). The tray mood `roast` is the coach's own face at a loss: Marzipan is sorry, Jason sighs, Vanessa looks from the side, Yuki looks away, Tm8 cackles. John's is a grin, so at a loss he shows `unimpressed`.

`header.svg` and `footer.svg` exist for John only and are website and README art; the app has no footer.
