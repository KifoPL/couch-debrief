# Design

The visual system of Couch Debrief. PRODUCT.md holds the product truth; this file holds the look.

## Scene

A player at a gaming PC in a dim room, game fullscreen on the main monitor, Couch Debrief glanced at between matches on a second monitor or after an alt-tab. So: dark, warm-tinted, readable at a glance, never bright enough to sting next to the game.

## Character: John Debrief

A whole gamepad seen from the front. The two thumbsticks are his eyes, a floating ink mouth sits below them, the shoulder buttons are his brows, the cable is his tail (and the floor line in banners). No limbs. Source art: `src/CouchDebrief.App/Assets/john/` (hand-authored SVG, plain shapes only, no filters, masks or clip paths so Svg.Skia renders it). Expression data for animation: `docs/john-expressions.md` (smug default, unimpressed, watching, blink, proud, asleep, shocked; node counts constant so poses morph by lerping numbers).

- The coach's first name is user-chosen; the art does not change with it.
- 16 and 32 px icons are hand-pixelled; never rasterise the 256 art down to them.
- Never use any real game's or console maker's logos, cars or controller trademarks.

## Colors (Committed: John's coral against a tinted night room)

| Token | Hex | Use |
|---|---|---|
| Room | `#15142A` | window background |
| Cushion | `#211F40` | cards, footer bar of dialogs |
| Seam | `#2F2C57` | 1 px card borders |
| Ink | `#1D1B38` | text on coral, John's pupils and mouth |
| Shell (accent) | `#FF5B3A` | primary buttons, toggles, John |
| Shell shade | `#D43D22` | cable lines, accent on light theme |
| Marigold | `#FFC531` | small highlights, inline errors |
| Couch teal | `#2E9CA3` | the couch, reserved for art |
| Paper | `#FFF9F2` | primary text |
| Muted text | `#B8B3DB` | secondary text, labels (tinted, never grey) |

## Typography

- Display: Fredoka SemiBold (bundled static instance, OFL) for the title, John's status line, card headings. Rounded like John's shell.
- UI and body: Inter (Avalonia.Fonts.Inter) at Fluent2 defaults.
- Labels: 13 px semibold muted, sentence case, no eyebrows above headings.
- Times use tabular numerals.

## Components

- Cards ("cushions"): Cushion fill, 1 px Seam border, radius 14, padding 20. One elevation method: border, no shadow. Never nest cards.
- Primary button: Shell fill, Ink text. One primary per surface.
- Fluent2 theme with the accent palette set to Shell (dark) / Shell shade (light).

## Layout

- Main window: header art in a Viewbox (art and title scale together; John never collides with the title), John's status line in display type under it, then content capped at 880 px, footer art pinned to the bottom.
- Dashboard (main window content): John's line first (display 24, rule based in `CoachLine`, one to two lines), the watcher status muted under it. Then "Your numbers" with a 7 days / 30 days / All time pill switch (checked pill: Shell border), three equal cushions (win rate, time in game, rank) with one big display number each, a "Per match" cushion with four numbers in a row, and a "Wins vs losses" table where only the stat with the worst loss gap is marked, in Marigold. The session's replay list stays below.
- Settings: own window, sections with a label each, sticky Save/Cancel bar.

## Not yet decided

- Motion: John's idle (blink, gaze drift) and expression changes on events. Use exponential ease-outs, no overshoot, and one authored moment per event.
- Light theme: tokens exist only for dark.
