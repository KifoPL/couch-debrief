# Design

The visual system of Couch Debrief. PRODUCT.md holds the product truth; this file holds the look.

## Scene

A player at a gaming PC in a dim room, game fullscreen on the main monitor, Couch Debrief glanced at between matches on a second monitor or after an alt-tab. So: dark, warm-tinted, readable at a glance, never bright enough to sting next to the game.

## Character: John Debrief

A whole gamepad seen from the front. The two thumbsticks are his eyes, a floating ink mouth sits below them, the shoulder buttons are his brows, the cable is his tail (and the floor line in banners). No limbs. Source art: `src/CouchDebrief.App/Assets/john/` (hand-authored SVG, plain shapes only, no filters, masks or clip paths so Svg.Skia renders it; the one exception is the tone portraits' rounded-tile `clipPath`, a single rect clip on the whole tile). Expression data for animation: `docs/john-expressions.md` (smug default, unimpressed, watching, blink, proud, asleep, shocked; node counts constant so poses morph by lerping numbers).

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
| Shell (accent) | `#FF5B3A` | John, primary buttons, checked pills, links: brand and action, never "bad" |
| Shell shade | `#D43D22` | cable lines, accent on light theme |
| Marigold | `#FFC531` | the fix only: the Next game strip edge and label, the 15-game goal in its place (edge, label, played games on the bar), the worst wins-vs-losses row (the strip's sentence and the row not while the coach says there is nothing to fix); inline errors in Settings |
| Couch teal | `#2E9CA3` | the couch in the art |
| Paper | `#FFF9F2` | primary text, focus rings, today's day bar |
| Muted text | `#B8B3DB` | secondary text, labels (tinted, never grey) |

### Data tokens

| Token | Hex | Use |
|---|---|---|
| Win | `#5CC8CE` | wins: bars, W dots, win titles, "better" arrows (couch teal lightened, 7.9:1 on Cushion) |
| Loss | `#8A85B8` | losses: bars, L rings, teammate-left rings; also earlier days' play bars (dusk, 4.6:1 on Cushion) |
| Seam | `#2F2C57` | card borders, unchecked pill outlines |

Losses are never coral. Meaning never rests on colour alone: dots carry W/L and fill vs ring, arrows carry the direction, the worst row carries a "Fix this next" tag.

## Typography

- Display: Fredoka SemiBold (bundled static instance, OFL) for John's speech bubble, big numbers and card headings. Rounded like John's shell.
- Display steps: 52 (the one dominant number, win rate), 36 (secondary tile number), 26 (per-match numbers), 22 (John's line, empty-state heading), 17 on a 24 px line (his answer to a question).
- John's words and player names go through `JohnText`: Fredoka has no ready-made ą or ś, so the letters are put together from letter and mark for drawing. If Fredoka lacks one letter of a text, the whole text is Inter Medium; never two fonts in one line. Copy, the AI prompt and the screen reader get normal (NFC) text.
- UI and body: Inter (Avalonia.Fonts.Inter) at Fluent2 defaults.
- Labels: 13 px semibold muted, sentence case, no eyebrows above headings.
- Times use tabular numerals.

## Components

- Cards ("cushions"): Cushion fill, 1 px Seam border, radius 14, padding 20. One elevation method: border, no shadow. Never nest cards.
- Primary button: Shell fill, Ink text. One primary per surface.
- Quiet button (Settings): transparent pill, Seam border, Paper text, Cushion on hover; same shape as the period pills.
- Link button: Shell text, underline on hover. Secondary actions such as "Add an AI key" in the empty state.
- Goals against (session card): a disclosure, a small muted chevron and "4 goals against" in 13 px semibold Paper, underline on hover and focus; a toggle, so a screen reader hears whether it is open. Opens in place: one row per goal between Seam lines, the time into the replay muted in the card's 64 px time column, one plain sentence on the right. Facts only, by rule, the same in every tone; no jokes, no advice, no AI. Without a list, one muted line says why ("No goals against."). "Show me", a link on the right of each row, opens the goal in Rocket League; its state is one muted 13 px line under the sentence, with the next step as a link in it. While one opens it says "Opening" with the pending bar and every other one is off, in muted text; in a match, or while the app cannot tell if one is on, all are off and one line under the list says which. A replay that opens without the jump says the goal's time. Before the game's file changes it asks ("Turn it on", "Not now"). A row without a start frame has no link. Always "goals against", never "goals" alone: "Goal" is the 15-game goal. Under John's bubble the link "See the 4 goals against" comes first, before Copy; it opens the newest game's list, scrolls the card into sight and moves the focus there. Gone with a session summary; the link row is hidden when it is empty.
- Period pills: Seam outline; checked is filled Shell with Ink text.
- Mode pills: "2v2 · 3v3 · 1v1", only the modes you have played, in that order, 12 px before the period pills and styled like them. Hidden when there is only one mode. Open on the newest game's mode; everything below them is that mode, except "Played today" and the day bars.
- Focus: 2 px Paper ring on every custom control.
- Speech bubble: Cushion fill, no border, radius 18, a 14 px tail pointing at John, Fredoka 22.
- Ask the coach (under the bubble, once there are games and an AI): a 42 px pill, Room fill, 1 px Loss border, 2 px Paper border on focus, and a 32 px Shell arrow that is off without text or while he answers. It never takes the focus by itself. The last exchange takes the place of his take: the question in 14 px semibold Paper, the answer in his bubble in Fredoka 17/24, at most 640 px wide, with "Back to the session", "Back to the take" or "Done" under the field. Waiting is one muted line and the pending bar; an error is one muted line and its one action. Without an AI, one line with "Set up the coach" replaces the field, unless his bubble already offers it. Without games, nothing shows. A new saved game puts his take back, but not while a question waits: the answer comes in where the player looks. An answer or error that arrives after "Back to ..." opens the bubble again, without taking the focus or the typed text. A ChatGPT plan at its limit has two links, "Manage usage" and "Use an API key"; without Copilot's files the bubble has the line and action of his takes. A question that failed on the AI setup offers "Try again" once that is saved; the talk is forgotten on a new session or another player.
- Next game strip: Cushion fill, radius 14, 3 px Marigold left edge, "Next game" label in Marigold, one 16 px semibold sentence with the stat and the fix. Hidden, with the "Fix this next" label and the row's Marigold, while a take or a session summary with nothing to fix is in the bubble (45 minutes at most); the row and its numbers stay. From 10 counting games in the mode the 15-game goal takes its place.
- 15-game goal: the Next game strip, grown; one place on the dashboard says what to fix. Offer: the strip's sentence, then the question with "Pick another" (link), "Not now" (soft link: muted) and "Start" (primary); picking opens one radio group of Cushion rows (Seam border, picked: Shell border and dot, "John's pick" as an outlined chip, today's value muted on the right). Declined: only the link "Set a 15-game goal". Running: "Goal: ..." in Marigold, "n of 15 games", a bar of 15 rounded segments (played: Marigold fill, still to come: Loss outline), one 16 px semibold sentence with the numbers and the fix under it; "End goal" (soft link) asks inline first. The bar only counts games, it never says better or worse. Done: the verdict chip ("↑ Improved" in teal, "↓ Worse", "≈ No change") with both numbers, John's words in Fredoka 18, "Next goal" (primary). The newest segment fades in once (200 ms) and the verdict fades in with an 8 px rise (200 ms); neither with animations off.
- Coach tiles (Settings, top of "Your coach"): one radio group of three Cushion tiles side by side (8 px apart), radius 14, Seam border, padding 8,12; the coach's 64 px face, Fredoka 16 first name, 13 px muted pronouns, a 14 px dot top right. John he/him, Jane she/her, Jules they/them; the picked tile shows a typed name. Picked, hover and focus as the tone rows. The name field below renames the picked coach; the header engineer and tone portraits show the picked coach at once.
- Tone rows (Settings, under "Your coach"): one radio group of three Cushion rows, radius 14, Seam border; 64 px tone portrait, Fredoka 17 name, 13 px muted attitude, a 16 px dot on the right. Picked: Shell border and filled Shell dot, switched at once; hover: muted border.
- Verdict chip: what the coach's take on this game is about, so it never names another stat: the game against your usual game with the same result, or what a teammate did in a loss. Seam-outlined pill (radius 10), 12 px semibold muted arrow + word ("↑ Better", "↓ Worse", "≈ Usual", "New bar"; "Tough luck", without an arrow, for a loss that came down to a teammate); teal text and outline only for Better. Better is praise, so it needs more than a small gap: a count at least one whole time under usual, 15% less time on zero boost, or every shot on target from 3 shots a game; double commits while behind never earn it. Followed by one 13 px sentence with both numbers (every shot on target counts the shots instead: "3 of 3 shots on target"), or the fact about the teammate, never a name. Under John's bubble for the newest game and on each session card.
- Tonight strip: once the game closes, one cushion (padding 18,12) with the session's W/L dots and one 16 px semibold sentence naming the stat the summary is about: the one to fix, else the one that went well (same bar as "↑ Better"; every shot on target reads "5 of 5"). Sits right under the hero, above the Next game strip; gone when the game starts again.
- Save reminder offer: one cushion (padding 18,12) in the shape of the start-with-Windows question, under it and above the Next game strip. Title, one 13 px muted line, "Not now" (quiet) and "Remind me" (primary; "Try again" after a problem, with the reason in the muted line). The dashboard asks one thing at a time: start with Windows, then the goal, then this. After a yes the card goes, or keeps only its text ("Restart Rocket League to finish") until the game restarts.
- Save reminder band (`SaveBand`): when a match ends with no saved replay, a full-width Shell band above the scrolling column, so it shows at any scroll position; the dashboard moves down while it shows. At least 144 px high, padding 32,14, content capped at 880 px: the coach's 108 px tone portrait in a 4 px Ink rim (radius 28), 24 px, one line in Fredoka 44/52, Ink. "Got it." turns it teal (Win) for 1.5 s. No buttons, no close mark. A still picture, never the animated John. The window never opens, comes to the front or takes the focus for it; the short sound (two knocks) is the signal over the game.
- Save reminder switch (Settings, "Replays", under the folder): the switch and one 13 px line that says the state of the connection. Muted; Marigold only when the player has to do something about it. While it is on, "Play a sound with it" under it, and with that on one row: "Volume", a slider from 10 to 100 in steps of 5, the percent in tabular figures, and "Hear it", which plays the volume on screen before Save. When it could not play, one 13 px Marigold line under the row says so and what to check, until a try plays.
- Fluent2 theme with the accent palette set to Shell (dark) / Shell shade (light).

## Layout

- Main window: one scrolling column capped at 880 px. No big title (the window has one) and no footer art.
- Hero (at most about 150 px): John on the couch on the left (168 x 126), his line in the speech bubble, the watcher status muted under it, Settings top right. John's face follows the line (`CoachMood`: asleep for idle or played too long, unimpressed for a loss streak or a big gap, proud for a win streak, watching while the game runs, shocked when the teammate just left, smug otherwise). With a take: proud after a win, a roast after a loss with something to fix, watching (tray: shocked) after any other loss. A session summary does the same with the session's record (idle and smug when it was even). Both let go after 45 minutes.
- Next game strip right under the hero, full width, whenever there is a behaviour gap to fix and the coach is not saying there is nothing to fix; the 15-game goal instead of it from 10 counting games.
- "Your numbers" with the period pills, then an asymmetric grid with one dominant tile:
  - Row 1 (3* / 2*): Win rate (52 px number, change vs the previous period, W/L dots for the last 10 games) and Played today (today as the number, 7 day bars with today in Paper, weekly average under them).
  - Row 2 (* / 196 px): Per match (four numbers with changes) and Teammate left early (N of M losses with a ring per loss, filled where the mate left).
  - Row 3: Wins vs losses as bar pairs, behaviour stats only (goals, shots and saves follow from winning), worst gap first, the worst row tagged "Fix this next".
  - Rank stays hidden until it is connected; no empty tiles.
- Changes compare with the same length of time just before (7 or 30 days); hidden for All time or when that period has fewer than 5 games.
- Empty state: the stat grid is hidden; John asleep, "Nothing to roast yet", three numbered steps, the AI key as a link.
- Fit: at 960 x 680 the hero, the strip and row 1 are above the fold; at 720 px wide nothing clips (rows keep their columns, text wraps).
- The session's replay list stays below. When the game starts, the last session's games stay on it, with what was open, under "Last session" (or "Last night's session", "Monday's session"); the first game saved in the new session replaces them all. They count for nothing in the new session, and John's bubble says nothing about them.

## Data visualisation

- Bars, not tables, wherever two numbers are compared: one shared scale per pair, so the longer bar is the worse or better side at a glance.
- Wins teal, losses dusk, in that order (wins on top); a small legend with the same bar swatches.
- Numbers stay next to the bars in tabular figures (wins / losses).
- Day bars: 44 px tall at most, 3 px minimum when there was any play, today in Paper, other days in dusk (Loss), a tooltip with the exact time.
- Dots for discrete results, never more than about 10 in a row.

## Motion

- Product rules: 150 to 250 ms, exponential ease-out, no overshoot, nothing decorative, nothing loops.
- The one exception is John himself (the dashboard header, 168 x 126): real character animation, approved in issue #12. He plays the clips of the issue #12 prototype (approved GIFs in `tests/CouchDebrief.Tests/Fixtures/john-gifs/`) through `src/CouchDebrief.App/John/`: idle he sits and breathes, blinks, glances around, follows the cursor with his eyes, dozes off after a while and wakes with a start when the cursor goes over him; watching, taking notes, roasting (per coach tone) and proud are reactions with anticipation, squash and stretch, follow-through and an in, loop and out. Never a cut or a crossfade between faces; where a clip jumps, the pose blends over 220 ms.
- John animates only while the window is shown and in front, and Rocket League is closed; with Windows animations off he holds the still pose of his state and nothing loops. The tray icon swaps faces on state changes and never animates.
- While Rocket League runs, nothing in the main window moves, also on a second monitor: John holds the still pose of his state, there is no pending bar (the line above it says enough), and the chevron does not turn. The one exception is the bar of "Show me" while it opens a replay, which the player asked for.
- The save reminder band has no motion: it is there at once, changes its words and goes.
- In the main window nothing fades or slides in, also with Rocket League closed: takes, summaries, answers, error lines, cards, the goal verdict, its newest segment and pending bars are there at once. A fade that starts from nothing can be stopped or paused by a game that starts or a hidden window, and Avalonia then leaves the words invisible (dev .182).
- While Rocket League runs, nothing in the question field moves: no pending bar, no blinking caret, and John keeps his pose.
- Opening the goals against: the chevron turns in 160 ms, not with animations off; the rows are there at once.
- Settings: own window, sections with a label each, sticky Save/Cancel bar.

## Not yet decided

- Light theme: tokens exist only for dark.
