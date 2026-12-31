---
version: 1
slug: "site-index-html"
primary_target: "site/index.html"
related_targets: []
---

# couchdebrief.com landing page (the couch)

Scope: site/index.html (landing). Mode: persuade. Audience: Rocket League players, beginners to low GC, glancing between matches. Job: understand in seconds that the app reads your saved replays and that you talk to a coach about them, then download. Proof: a conversation you can try, with example data (34% of shots on target in losses vs 58% in wins; the first FAQ answer says that it is an example); real screenshots of the app; no testimonials, counts or press. Constraints: existing world (DESIGN.md tokens, Fredoka, John), no Rocket League marks, no double-commit numbers in the page's own copy (a real screenshot may show them). Open: a real captured take from Michał's replays could replace the example later.

## Michał's rules for the site (feedback on the redesign, 2026-12-31)

These win over the direction contract below where they differ.

- Do not over-explain. Show the thing, and let the picture or the coach say it. If a sentence only describes what the visitor already sees, delete it.
- No labels on labels: no caption under a heading, no heading over a label, no note under a button. One element says one thing once.
- No note that the conversation is an example, and no note under the questions about typing your own or needing an AI. Those facts live in the FAQ.
- It must not look corporate: no landing-page template, no rows of heading plus grey paragraph, no equal card grids. It is a game thing with six characters.
- Motion is part of the design, not a finish. The coaches act in the page. Reduced motion still gets a complete still page.
- The room on the first screen has a clear parallax effect on scroll: its layers move at different speeds.
- The red X beside each item of "What it doesn't do" is important. Keep it, with its motion.
- Chosen base: all six coaches on one long couch as the first screen. The rest of the page is not the front of the couch; it is full-width scenes in strong colours with very large type.

## Direction contract

THESIS: You walk into the coaches' living room at night. All six sit on one long couch and one of them is already talking about your games. The category default (logo, tagline, feature grid, screenshot carousel) is refused, and so is a page that explains what the visitor can see.

OWN-WORLD: The first screen is the room: navy wall, neon name, lamp, window, teal couch, violet rug, dark plants close to the eye. Below it each scene owns one flat colour, from edge to edge: violet rug, dark TV room, teal pitch, marigold, paper, pink, night. Each scene cuts into the one above with its own drawn edge (fringe, hill, scallops, zigzag, waves). Coral is for the one action, the cable and the crosses. Paper bubbles with a tail are what a coach says. Fredoka, very large. Team blue and team orange only on the drawn scoreboard and in the real app pictures.

STORY: A coach says one thing about your games; pick a question or another coach and the numbers stay while the words change. The rug runs into "Save the replay.": the replay rides the cable to John and lands on his head. A TV shows the two real views of the app, with a remote. A drawn pitch shows where you were on each goal against, and Show me plays it. Fifteen games fill up and get their verdict. Tm8 stamps the four things the app doesn't do. The replays stay locked on the PC while the stats go to the AI. Ten questions. The same couch again, with all six looking at the download button.

FIRST VIEWPORT: The h1 (neon) and one plain line at the top left, Download for Windows at the top right, the lamp and the window between them. The bubble hangs over the coach who talks. The couch has the full width, with the names on its cushions as the picker; the other five look at the one who talks. Four prepared questions lie on the rug. No other text and no navigation: the links are in the footer.

PHONE: The arms of the couch go over the edge of the screen, so all six coaches and their names (13 px or more) are visible without a swipe. The TV shows a close crop of the 720 px app window. Touch targets are 44 px or more.

MOTION: The layers of the room leave at different speeds on scroll and shift a little with the mouse. Scenes are led by the scroll (replay, ball, goals, fifteen dots); they never take the scroll over. The lamp is a real switch. Only coaches on the screen run, in one loop of about 60 pictures a second, and nothing runs in a hidden tab.

STATES: Without JS: the whole page as a still picture, John's line in the bubble, one goal on the pitch, one channel on the TV, and no controls that do nothing. Reduced motion: complete and still, controls work, whole answers at once. The coaches below the first screen start when they are near. If a script does not load, the page is the no-JS page. The picked coach is above the neighbours, so a raised hand is never covered.

FORM: Direction D of the redesign, "all six on the couch, then drawn scenes", chosen by Michał on 2026-12-31 from mockups.

FINISH: "unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance"

Code: site/index.html (text and drawings), site/assets/home.css, site/assets/home.js (the page), site/assets/john.js and coaches.js (the rig, John, and the other five). base.css is shared with the docs pages. A rig is drawn without a couch; sit-*.svg are the approved coach pictures of the app, with the couch taken out.

Rasters: site/assets/screens/* are rendered by the test suite (SCREENSHOT_DIR, and SCREENSHOT_SCALE=2 for @2x), then compressed with pngquant. conversation: ask-04-answer-960x680. dashboard: dashboard. conversation-phone: ask-04-answer-720x680 @2x, crop 1064x726 at 357,604. dashboard-phone: dashboard-narrow @2x, crop 820x560 at 44,480. The first two match the app at d66f6ec, the phone crops at 5298f13. docs/launch/coach-loop.*: recorded from this page, see docs/launch/README.md.
