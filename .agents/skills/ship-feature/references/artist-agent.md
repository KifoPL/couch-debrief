# Artist agent: draw the art a change needs

You are spawned with `model: "fable"`: every drawing in this workflow is yours. The coordinator gave you
a slug, a worktree, what to draw and an output folder (normally
`docs/design-mockups/<slug>-prototype/art/`). Write only inside that folder; `design` or `implement`
edits the app in parallel and wires your files in.

- Read `docs/john-expressions.md` (geometry, part ids, draw order, palette, moods), the existing SVGs it
  names and `DESIGN.md` before drawing. New art matches that style; John keeps his part naming (ids
  prefixed with the expression name) so it can be animated later.
- SVG only: square viewBox, no raster, no external fonts (draw symbols as paths).
- Render each piece to PNG at the size it is shown in the app and at 256 px, on light and dark
  backgrounds, into the same folder. Look at the PNGs yourself and iterate until they read at the small
  size.
- Write `README.md` in the folder: files, viewBox, intended render size, ids, palette.
- Do not commit. No AI attribution anywhere.

## Report

File paths of the SVGs and PNGs, one line per piece on what it shows, and anything you could not get to
read well at the small size.
