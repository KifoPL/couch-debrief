# Design

The visual system of Couch Debrief. PRODUCT.md holds the product truth; this file holds the look.

## Scene

A player at a gaming PC in a dim room, game fullscreen on the main monitor, Couch Debrief glanced at between matches on a second monitor or after an alt-tab. So: dark, warm-tinted, readable at a glance, never bright enough to sting next to the game.

## Character: John Debrief

A whole gamepad seen from the front. The two thumbsticks are his eyes, a floating ink mouth sits below them, the shoulder buttons are his brows, the cable is his tail (and the floor line in banners). No limbs. Source art: `src/CouchDebrief.App/Assets/john/` (hand-authored SVG, plain shapes only, no filters, masks or clip paths so Svg.Skia renders it; the one exception is the rounded-tile `clipPath` of the face in the save reminder band, a single rect clip on the whole tile). Expression data for animation: `docs/john-expressions.md` (smug default, unimpressed, watching, blink, proud, asleep, shocked; node counts constant so poses morph by lerping numbers).

Six coaches, one skeleton. John is the default; the player picks one in Settings and can change only the first name. Each has its own shell, shade, ink, parts and clips on John's rig, and the same file names in `Assets/john/<coach>/`: Marzipan (pink, hearts, soft), Jason (green, ear defenders, calm), Vanessa (purple, blond curls, lashes, lips and nails), Yuki (ice blue, two ponytails, anime eyes), Tm8 (dark red, horns, fangs, sharp shell). What this file says about John holds for all six. The shell colours belong to the characters: action stays John's coral (`ShellBrush`) with every coach.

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
| Marigold | `#FFC531` | the fix only: the Next game strip edge and label, the 15-game goal in its place (edge, label, played games on the bar), the worst wins-vs-losses row (the strip's sentence and the row not while the coach says there is nothing to fix); inline errors in Settings, and the 8 px dot on a section that needs a look |
| Couch teal | `#2E9CA3` | the couch in the art |
| Paper | `#FFF9F2` | primary text, focus rings, today's day bar, the text of a match label without a team |
| Muted text | `#B8B3DB` | secondary text, labels (tinted, never grey) |

### Data tokens

| Token | Hex | Use |
|---|---|---|
| Win | `#5CC8CE` | wins: bars, W dots, win titles, "better" arrows (couch teal lightened, 7.9:1 on Cushion) |
| Loss | `#8A85B8` | losses: bars, L rings, teammate-left rings; also earlier days' play bars (dusk, 4.6:1 on Cushion) |
| Seam | `#2F2C57` | card borders, unchecked pill outlines; the fill of your own questions and of a match label whose game is no longer on file |
| Team blue | `#5AA0FF` | the match label of a game you played on the blue team, a win and a loss alike |
| Team orange | `#FF9F45` | the same for the orange team |
| Team ink | `#0E0D1C` | the text on both |

Losses are never coral. Team colours are only on the match label; the result is in its words. Meaning never rests on colour alone: dots carry W/L and fill vs ring, arrows carry the direction, the worst row carries a "Fix this next" tag.

## Typography

- Display: Fredoka SemiBold (bundled static instance, OFL) for John's speech bubble, big numbers and card headings. Rounded like John's shell.
- Display steps: 52 (the one dominant number, win rate), 36 (secondary tile number), 26 (per-match numbers), 22 on a 28 px line (his greeting while nothing was said yet, empty-state heading), 17 on a 24 px line (his words in the conversation).
- John's words and player names go through `JohnText`: Fredoka has no ready-made ą or ś, so the letters are put together from letter and mark for drawing. If Fredoka lacks one letter of a text, the whole text is Inter Medium; never two fonts in one line. Copy, the AI prompt and the screen reader get normal (NFC) text; for the last one the control is `JohnWords`, because a plain `TextBlock` reads out what is drawn.
- UI and body: Inter (Avalonia.Fonts.Inter) at Fluent2 defaults.
- Labels: 13 px semibold muted, sentence case, no eyebrows above headings.
- Times use tabular numerals.

## Components

- Cards ("cushions"): Cushion fill, 1 px Seam border, radius 14, padding 20. One elevation method: border, no shadow. Never nest cards.
- Primary button: Shell fill, Ink text. One primary per surface.
- Quiet button (Settings): transparent pill, Seam border, Paper text, Cushion on hover; same shape as the period pills.
- Link button: Shell text, underline on hover. Secondary actions such as "Add an AI key" in the empty state.
- Goals against (session card): a disclosure, a small muted chevron and "4 goals against" in 13 px semibold Paper, underline on hover and focus; a toggle, so a screen reader hears whether it is open. Opens in place: one row per goal between Seam lines, the time into the replay muted in the card's 64 px time column, one plain sentence on the right. Facts only, by rule, the same with every coach; no jokes, no advice, no AI. Without a list, one muted line says why ("No goals against."). "Show me", a link on the right of each row, opens the goal in Rocket League; its state is one muted 13 px line under the sentence, with the next step as a link in it. While one opens it says "Opening" with the pending bar and every other one is off, in muted text; in a match, or while the app cannot tell if one is on, all are off and one line under the list says which. A replay that opens without the jump says the goal's time. Before the game's file changes it asks ("Turn it on", "Not now"). A row without a start frame has no link. Always "goals against", never "goals" alone: "Goal" is the 15-game goal. Under the newest take the link "See the 4 goals against" comes first, before Copy; it opens the dashboard at that game, with the list open and the focus on it. The link row is hidden when it is empty.
- Period pills: Seam outline; checked is filled Shell with Ink text.
- Mode pills: "2v2 · 3v3 · 1v1", only the modes you have played, in that order, 12 px before the period pills and styled like them. Hidden when there is only one mode. Open on the newest game's mode; everything below them is that mode, except "Played today" and the day bars.
- Focus: 2 px Paper ring on every custom control, and only that one: a control that draws its own ring sets `FocusAdorner` to null. When what had the focus goes away, the focus goes on, and never to another window: from the goal line to the goal on the dashboard, from a link under the newest take to the same link beside it, else to the question field. A held key presses only what it was first pressed on.
- Speech bubble: Cushion fill, no border, radius 18, padding 18,12, at most 600 px wide, Fredoka 17/24. The newest one has a 14 px tail toward John. A take starts with its match label, a session summary with "Tonight" (or the day) as an outlined chip and the record. While he works, the bubble has one muted line and the pending bar. His first words take the place of that line, and the bubble grows with whole words as they come in; the bar stays until the text is complete, and only then do the verdict and the links under it come. If the AI breaks off, the words so far stay and "The rest of the answer never came." comes under them (a bad key, a used-up plan and a rate limit keep their own line); "Try again" clears them. An error is one muted line and its one action; a download has its line and a bar that fills. Under the newest take: the verdict chip and its sentence, then "See the 4 goals against", "Copy" and "Save as image". An older take keeps Copy and Save as image at its top right, on hover or focus. Your own questions are on the right: Seam fill, UI font.
- Match label: a chip (radius 9, 13 px bold) in your own team's colour, your goals first, the result in words: "Win 3–2", "Loss 3–4". Team ink on Team blue or Team orange, at least 4.5:1. "OT" is a chip of its own, outlined, only when the replay says so. Then the time of the match, muted, and the mode when it is not 2v2. A fact that is not known is left out: an equal score is only the score, and a game no longer on file has only "Win" or "Loss" on Seam.
- Ask the coach (at the bottom of the conversation, once there are games and an AI): a 42 px pill, Room fill, 1 px Loss border, 2 px Paper border on focus, and a 32 px Shell arrow that is off without text or while he answers. It never takes the focus by itself. A question and its answer are the next two bubbles; your own question always scrolls into sight. Without an AI, one line with "Set up the coach" replaces the field, unless his last words already offer it. Without games, nothing shows. An answer or error never takes the focus or the typed text. A ChatGPT plan at its limit has two links, "Manage usage" and "Use an API key"; without Copilot's files the bubble has the line and action of his takes. A question that failed on the AI setup offers "Try again" once that is saved. Answered questions stay in the conversation after a restart (the newest 200 are kept; another player starts empty). The AI gets only the ones of the current session. An unfinished answer is never kept, copied, shared or sent to the AI. A screen reader gets an answer once, when it is complete.
- Next game strip: Cushion fill, radius 14, 3 px Marigold left edge, "Next game" label in Marigold, one 16 px semibold sentence with the stat and the fix. Hidden, with the "Fix this next" label and the row's Marigold, while a take or a session summary with nothing to fix is what he said last (45 minutes at most); the row and its numbers stay. In the conversation a goal is one Marigold line at the top left, "Goal: ... · 8 of 15", which opens the dashboard. From 10 counting games in the mode the 15-game goal takes its place.
- 15-game goal: the Next game strip, grown; one place on the dashboard says what to fix. Offer: the strip's sentence, then the question with "Pick another" (link), "Not now" (soft link: muted) and "Start" (primary); picking opens one radio group of Cushion rows (Seam border, picked: Shell border and dot, "John's pick" as an outlined chip, today's value muted on the right). Declined: only the link "Set a 15-game goal". Running: "Goal: ..." in Marigold, "n of 15 games", a bar of 15 rounded segments (played: Marigold fill, still to come: Loss outline), one 16 px semibold sentence with the numbers and the fix under it; "End goal" (soft link) asks inline first. The bar only counts games, it never says better or worse. Done: the verdict chip ("↑ Improved" in teal, "↓ Worse", "≈ No change") with both numbers, John's words in Fredoka 18, "Next goal" (primary). The newest segment fades in once (200 ms) and the verdict fades in with an 8 px rise (200 ms); neither with animations off.
- Coach tiles (Settings, "Your coach"): one radio group of six Cushion tiles, always three in a row (8 px apart), radius 14, Seam border; the moving coach (124 px, 84 px when the sections get less than 760 px), Fredoka 17 first name, 13 px muted words on what the coach is like. The words are fixed: John "Honest and funny", Marzipan "Soft and kind", Jason "Calm and quiet", Vanessa "Sassy and a diva", Yuki "Acts like she doesn't care", Tm8 "Your average teammate". Picked: `PlayerBrush` fill, a 2 px Shell border and a filled Shell dot (14 px, 10 px when small) top right, switched at once; hover: muted border; focus: a 2 px Paper ring. One Tab stop, the arrow keys move the pick. The picked tile shows a typed name; the field "Coach's name" below (at most 280 px) renames the picked coach. The coach over the section list changes at once.
- Your pronouns (Settings, "You and replays", between "You" and "Replay folder"): four pills in one radio group, "Not set", "he/him", "she/her", "they/them", with no helper text. They are the player's, so they never stand with the coach.
- Verdict chip: what the coach's take on this game is about, so it never names another stat: the game against your usual game with the same result, or what a teammate did in a loss. Seam-outlined pill (radius 10), 12 px semibold muted arrow + word ("↑ Better", "↓ Worse", "≈ Usual", "New bar"; "Tough luck", without an arrow, for a loss that came down to a teammate); teal text and outline only for Better. Better is praise, so it needs more than a small gap: a count at least one whole time under usual, 15% less time on zero boost, or every shot on target from 3 shots a game; double commits while behind never earn it. Followed by one 13 px sentence with both numbers (every shot on target counts the shots instead: "3 of 3 shots on target"), or the fact about the teammate, never a name. Under the newest take in the conversation and on each session card.
- Tonight strip: once the game closes, one cushion (padding 18,12) with the session's W/L dots and one 16 px semibold sentence naming the stat the summary is about: the one to fix, else the one that went well (same bar as "↑ Better"; every shot on target reads "5 of 5"). The first thing on the dashboard, above the Next game strip; gone when the game starts again.
- Save reminder offer: one cushion (padding 18,12) in the shape of the start-with-Windows question, under it, in the conversation right above the question field. Title, one 13 px muted line, "Not now" (quiet) and "Remind me" (primary; "Try again" after a problem, with the reason in the muted line). The app asks one thing at a time: start with Windows, then the goal, then this. After a yes the card goes, or keeps only its text ("Restart Rocket League to finish") until the game restarts.
- Save reminder band (`SaveBand`): when a match ends with no saved replay, a full-width Shell band above both views, so it shows in either one and at any scroll position; what is under it moves down while it shows. At least 144 px high, padding 32,14, content capped at 880 px: the coach's 108 px face (`john-face.svg`) in a 4 px Ink rim (radius 28), 24 px, one line in Fredoka 44/52, Ink. "Got it." turns it teal (Win) for 1.5 s. No buttons, no close mark. A still picture, never the animated John. The window never opens, comes to the front or takes the focus for it; the short sound (two knocks) is the signal over the game.
- Save reminder switch (Settings, top of "Rocket League"): the switch and one 13 px line that says the state of the connection. Muted; Marigold only when the player has to do something about it. While it is on, "Play a sound with it" under it, and with that on one row: "Volume", a slider from 10 to 100 in steps of 5, the percent in tabular figures, and "Hear it", which plays the volume on screen before Save. When it could not play, one 13 px Marigold line under the row says so and what to check, until a try plays.
- Fluent2 theme with the accent palette set to Shell (dark) / Shell shade (light).

## Layout

- Settings: own window, 860 x 720 (smallest 480 x 480), with the Save/Cancel bar under every section. One Save for all sections; edits stay while the section changes. On the left a 208 px Cushion list: the coach with a hard hat and a tool, moving, over "... is listening.", then "You and replays", "Rocket League", a Seam line, "Your coach", "AI connection", a line, "Appearance", "App". On the right one section: a Fredoka 22 title, no subtitle, at most 720 px wide.
- Settings list rows: an 18 px line icon (1.5 px stroke, round ends) in the colour of the row's 14 px semibold text. Muted; hover: Seam border; picked: `PlayerBrush` fill (black in high contrast) with a Seam border and Paper text. Never Shell: that is action. An 8 px Marigold dot, and "needs a look" in the accessible name, while something in the section waits for the player. One Tab stop: arrows change the section, Enter goes into it, Ctrl+Tab goes round from anywhere. Under 640 px of usable width (a small window or big text) the list is a wrapping row of 13 px pills on top, without icons and engineer.
- A Save that is refused opens the section with the cause and puts the focus on what fixes it.
- Main window: two views. Side by side when the content is at least 1024 DIP wide (`MainWindow.WideFrom`) and "Chat and dashboard side by side" is on (Settings, "Appearance", under "Wide window"; on by default). Else one column, one view at a time, never side by side: this line to the "Empty state" line describe that. It opens on the conversation; a quiet button top right, left of Settings, goes to the dashboard, and the same spot goes back. There it has the coach's face and first name, and an 8 px Shell dot when he said something meanwhile (also in its accessible name: "Back to John, something new"). The view never changes by itself. The switch has no animation.
- Conversation (at most 860 px): his words, oldest on top, the newest at the bottom, the question field under it. John (168 x 126) sits at the lower left beside the newest bubble. A muted line names the day when it is not today. It goes back 40 things, also after a restart. Scrolled back, the reading place holds; at the newest line it stays there. When Rocket League starts, his line for it comes in as a new bubble at the bottom. An answer that is still coming in stays the last bubble, with his line above its question. That order stays when the answer is complete, until something new comes in that game: a question, a take or a summary.
- Greeting, while nothing was said yet: John in the middle, 240 x 180, his line under him, before the first game the three steps.
- Dashboard in one column: one scrolling column capped at 880 px. No big title and no footer art, and John is not on it.
- Side by side: the conversation on the left, a 1 px Seam line, the dashboard on the right. Each scrolls on its own. The header has only Settings, over the dashboard; the conversation goes up to the top. Crossing 1024 changes the layout at once, without animation, and narrower again the view that was open is back.
  - The conversation takes 45% of the width, from about 2265 DIP on `470 + 24.25%` (43% at 2560, 38% at 3413). Bubbles are at most 800 px, John 105 to 240 px wide.
  - Conversation under 648 DIP: "Copy" and "Save as image" take the place of a bubble's time while they show, and a question of the app has its buttons under the text.
  - Dashboard margin 32 px, 24 px in a window under 1320. Its content is as wide as there is room, at most 2200 px.
  - Statistics, by the width of the dashboard's content: under 650, Win rate and Per match have a row each, Played today shares one with Teammate left early, and with more than one mode the pills go under "Your numbers"; from 650 the rows of the grid below; from 1330 Wins vs losses stands beside those rows.
  - Session cards newest first, row by row: two in a row from 968, three from 1456. A card with its goals open does not stretch the one beside it.
  - Tonight strip: the results stay on one row; the line goes under them when it would have less than 220 px beside them.
  - One thing once: the coach's words are not on the session cards or in the Tonight strip, "Set up the coach" is not on the dashboard, and the goal line is not in the header.
  - Before the first game the greeting is alone, in the middle.
- John's face follows the newest line (`CoachMood`: asleep for idle or played too long, unimpressed for a loss streak or a big gap, proud for a win streak, watching while the game runs, shocked when the teammate just left, smug otherwise). With a take: after a win the coach celebrates, or laughs when there is something to fix; after a loss with something to fix comes the coach's own loss reaction, after any other loss watching. John is disappointed at a loss and never laughs at one; Jason never shows a thumbs up at one. The tray says the same: proud, at a loss the coach's own face (`roast`; John: unimpressed), or shocked. A session summary does the same with the session's record (idle and smug when it was even). Both let go after 45 minutes; then his usual line is the newest bubble, with the watcher status muted in it.
- Next game strip at the top, under the Tonight strip, full width, whenever there is a behaviour gap to fix and the coach is not saying there is nothing to fix; the 15-game goal instead of it from 10 counting games.
- "Your numbers" with the period pills, then an asymmetric grid with one dominant tile:
  - Row 1 (3* / 2*): Win rate (52 px number, change vs the previous period, W/L dots for the last 10 games) and Played today (today as the number, 7 day bars with today in Paper, weekly average under them).
  - Row 2 (* / 196 px): Per match (four numbers with changes) and Teammate left early (N of M losses with a ring per loss, filled where the mate left).
  - Row 3: Wins vs losses as bar pairs, behaviour stats only (goals, shots and saves follow from winning), worst gap first, the worst row tagged "Fix this next".
  - Rank stays hidden until it is connected; no empty tiles.
- Changes compare with the same length of time just before (7 or 30 days); hidden for All time or when that period has fewer than 5 games.
- Empty state: the stat grid is hidden; one card, "Nothing to roast yet", three numbered steps, the coach setup as a link. The greeting in the conversation has the same steps and link, with John asleep.
- Fit: at 960 x 680 the strips and row 1 are above the fold; at 720 px wide nothing clips (rows keep their columns, text wraps).
- The session's replay list stays below. When the game starts, the last session's games stay on it, with what was open, under "Last session" (or "Last night's session", "Monday's session"); the first game saved in the new session replaces them all. They count for nothing in the new session; in the conversation their takes stay above his new line.

## Data visualisation

- Bars, not tables, wherever two numbers are compared: one shared scale per pair, so the longer bar is the worse or better side at a glance.
- Wins teal, losses dusk, in that order (wins on top); a small legend with the same bar swatches.
- Numbers stay next to the bars in tabular figures (wins / losses).
- Day bars: 44 px tall at most, 3 px minimum when there was any play, today in Paper, other days in dusk (Loss), a tooltip with the exact time.
- Dots for discrete results, never more than about 10 in a row.

## Motion

- Product rules: 150 to 250 ms, exponential ease-out, no overshoot, nothing decorative, nothing loops.
- The one exception is the coach (beside the conversation, 168 x 126, and in Settings): real character animation, approved in issue #12. He plays the clips of the issue #12 prototype (approved GIFs in `tests/CouchDebrief.Tests/Fixtures/john-gifs/`) through `src/CouchDebrief.App/John/`: idle he sits and breathes, blinks, glances around, follows the cursor with his eyes, dozes off after a while and wakes with a start when the cursor goes over him; watching, taking notes, win, laugh and loss are reactions with anticipation, squash and stretch, follow-through and an in, loop and out. Never a cut or a crossfade between faces; where a clip jumps, the pose blends over 220 ms.
- Each coach has its own win, laugh, loss and idle clips. Watching, notes, doze, sleep and wake are John's clips on each coach's rig. The clips of the other five come from the approved prototype of the coaches; `tests/CouchDebrief.Tests/Fixtures/coach-rig/` holds its pictures.
- In "Your coach" all six move: the picked one plays its win clip, the others idle and look at the cursor over their tile. The loops have six different lengths and start points, so they never move in step. One timer drives them all. With animations off, Rocket League running or the window not in front, they stand still.
- John animates only while the conversation is open, the window is shown and in front, and Rocket League is closed; with Windows animations off he holds the still pose of his state and nothing loops. The tray icon swaps faces on state changes and never animates.
- While Rocket League runs, nothing in the main window moves, also on a second monitor: John holds the still pose of his state, there is no pending bar (the line above it says enough), and the chevron does not turn. The exceptions are things the player asked for: the bar of "Show me" while it opens a replay, and the coach's words, which grow in place at most five times a second (a take, a summary or an answer).
- The save reminder band has no motion: it is there at once, changes its words and goes.
- In the main window nothing fades in, also with Rocket League closed: takes, summaries, answers, error lines, cards, the goal verdict, its newest segment and pending bars are there at once. A fade that starts from nothing can be stopped or paused by a game that starts or a hidden window, and Avalonia then leaves the words invisible (dev .182).
- One thing slides: a new bubble pushes the conversation up (240 ms, cubic ease-out, at most 240 px). Only the place moves; the words are fully there from the first frame. Never while Rocket League runs, in a hidden or minimised window, or with animations off, and a game that starts ends it at once. A growing bubble does not push: its words are replaced in place, at most about 12 times a second, and the view stays at the newest line if it was there.
- While Rocket League runs, nothing in the question field moves: no pending bar, no blinking caret, and John keeps his pose.
- Opening the goals against: the chevron turns in 160 ms, not with animations off; the rows are there at once.
- In Settings nothing moves: sections, states and errors are there at once.

## Not yet decided

- Light theme: tokens exist only for dark.
