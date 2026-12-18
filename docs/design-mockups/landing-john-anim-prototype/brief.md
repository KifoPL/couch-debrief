# Brief: animated John on the landing page (issue #32)

Base SHA: 9a4fc39 (origin/main, 2026-12-18). Branch `feature/landing-john-anim`.

## What

The landing page `site/index.html` (variant C, one-screen poster) shows John on his couch as two stacked
static SVGs (`site/assets/art/couch-smug.svg`, `couch-blink.svg`) with a CSS blink in `site/assets/base.css`.
Replace that with the approved character animation from issue #12:

- smooth idle loop (breathing, saccades, cable sway, blinks): the `idle-sit` clip;
- eyes follow the visitor's real mouse cursor: per-eye springs, `lookW` 1 while the mouse moved in the
  last second, eases to 0 over ~550 ms after that (rules in the source README, "Cursor follow");
- John on his couch, same place, size and composition as today; the cable/floor line under him
  (`.floor`) must still meet the couch as it does now.

## Source (read only, do not edit that branch)

`C:\Users\sitek\repos\couch-debrief.feature-animate-john\docs\design-mockups\animate-john-prototype\anim\`:
`john-anim.html` (rig + clip data + player), `clips.json` (expanded clips), `README.md` (rig, channels,
springs, cursor follow, porting notes). Port only what the page needs: the rig SVG, the evaluator, the
springs, the `idle-sit` clip, cursor follow. Not the review UI, not the other clips, no hands/props/zzz
unless `idle-sit` uses them.

## Constraints

- Plain static files under `site/` (GitHub Pages, no build step). One small `site/assets/john.js` (or
  similar) plus the inline or external rig SVG; keep the payload small (do not ship the whole 85 KB
  clips.json if only one clip is used).
- `prefers-reduced-motion: reduce`: a still John (smug pose), no loop, no cursor follow, no blink. React
  to the media query changing.
- No-JS fallback: the current static `couch-smug.svg` stays visible; JS swaps in the rig. No layout shift
  (same 4:3 box).
- Pause the loop when the tab is hidden or the scene is off screen (IntersectionObserver).
- Touch / no hover pointer: idle loop only, no cursor follow.
- Accessible name stays on the John element (`role="img"` + aria-label); the rig is `aria-hidden`.
- Tone: default (Honest) tint.
- Follow `DESIGN.md`, `PRODUCT.md`, `.impeccable/design-full.md` and use the `impeccable` skill.
