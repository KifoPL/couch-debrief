---
version: 1
slug: "site-index-html"
primary_target: "site/index.html"
related_targets: []
---

# couchdebrief.com landing page (the conversation)

Scope: site/index.html (landing). Mode: persuade. Audience: Rocket League players, beginners to low GC, glancing between matches. Job: understand in seconds that the app reads your saved replays and that you talk to a coach about them, then download. Proof: a conversation you can try, with labelled example data (34% of shots on target in losses vs 58% in wins); real screenshots of the app; no testimonials, counts or press. Constraints: existing world (DESIGN.md tokens, Fredoka, John), no Rocket League marks, every coach line labelled as an example, no double-commit numbers in the page's own copy (a real screenshot may show them). Open: a real captured take from Michał's replays could replace the example later.

## Direction contract

THESIS: The page opens on the app's own first screen: John on his couch and the bubble he just said, with questions you can ask him. The category default (logo, tagline, feature grid, screenshot carousel) is refused.

OWN-WORLD: Navy room ground, coral shell for the one action and the cable, marigold for the 15-game goal, teal couch; paper speech bubbles with a tail are what John says, Seam bubbles on the right are what you say; the match label is the only place for team blue and team orange; Fredoka for anything John says or counts.

STORY: The visitor reads a take, picks a question and gets an answer in the next bubble, picks another of the six coaches and sees the numbers stay while the coach on the couch and the words change; sees a saved replay carried along the cable to John, read, and turned into a labelled bubble; sees the two real views of the app; sees where they were on each goal against, with Show me, and asks John about it; sees a 15-game goal get its verdict; reads what the app doesn't do and what leaves the PC; downloads.

FIRST VIEWPORT: Two columns standing on the cable, which runs the full width as the floor. Left: the h1 (name large, one plain line) and the animated coach, big, John first. Right: the coach picker (six faces with names, and the picked one's few words under them) and the thread, a fixed-height window like the app's, newest bubble at the bottom with its tail toward the coach. Under the cable, left: Download for Windows (coral) and its facts; right: the line that says it is an example, four prepared questions as real buttons (all of it inside 1280x720), and what the app needs for real questions. An answer scrolls the thread and moves nothing else. One column on small screens: h1, download, picker (two rows of three), thread, the coach under their newest bubble, questions; the script holds the questions still while the thread grows above them, and gives the thread the height of the most talkative coach, so a pick moves nothing.

STATES: Without JS: John's takes and one question with its answer, no picker and no buttons. Reduced motion: a still picture of the picked coach, whole answers at once. The five other rigs load when the visitor first reaches for the picker; until then, or if that fails, the still picture stands in. A picked question stays in place, muted and off.

FORM: Conversation-led single scroll, a refinement of the bubble-led page (dealt position 7 of 7 (lead); seed:19614ff31f5b8057).

FINISH: "unreviewed and undocumented is unfinished; this build ends with the finish review, the verdict, DESIGN.md, and every shipping raster carrying its provenance"

Rasters: site/assets/screens/* are rendered by the test suite (SCREENSHOT_DIR, and SCREENSHOT_SCALE=2 for @2x), then compressed with pngquant. conversation: ask-04-answer-960x680. dashboard: dashboard. goals-against: ask-15-goals-show-me-960x1500 cropped to the open list. settings: settings-coach (860x720, from Settings_window_renders). All four match the app at d66f6ec.
