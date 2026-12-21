# Site redesign (couchdebrief.com)

Proposal: three first-viewport sketches (`a.html`, `b.html`, `c.html`, with `a.png`..`c.png`), shown on `index.html`.
Advisor: Fable reviewed the sketches and, later, the build.

## Decision (2026-12-21)

- Michał picked **A, "John says it first"**: the headline is the coach's take inside a speech bubble, with a live Gentle / Honest / Savage switch; the stat stays fixed and John's face follows the tone.
- Keep the existing visual world (John, navy, coral, marigold, teal, Fredoka). The page shows the app working: replay saved, coach reads it, one fix with a number, the number moving over a week.
- Example stat is shots on target (58% in wins vs 34% in losses), always labelled as example data. No double-commit numbers (that detector over-counted). Every coach line on the page is labelled as an example.
- Art drawn by Fable in `art/` (gentle, savage, reading, impressed poses, replay token, rig number sets in `art/README.md`); shipped copies live in `site/assets/art/`.
