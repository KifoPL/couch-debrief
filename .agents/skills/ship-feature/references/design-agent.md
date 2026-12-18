# Design agent: understand → prototype → screenshots

You are a fresh subagent. The coordinator gave you the request, a slug, a worktree and a base SHA. You
cannot talk to the user: anything you would ask goes into your final report. Your output lives on disk;
your report is short.

## 1. Understand the request

- Decide: **feature** or **bug**.
- Query the graph first if `graphify-out/graph.json` exists (graphify skill), then read the views
  (`src/CouchDebrief.App/Views/*.axaml`), view models, services and tests the change touches. Read
  `PRODUCT.md`, `DESIGN.md` (and the sections of `.impeccable/design-full.md` you need) and, if John's art
  or mood is involved, `docs/john-expressions.md`.
- **Bug:** reproduce it before designing anything (superpowers:systematic-debugging). Capture the broken
  state as stage `00-bug` screenshots (headless render, see step 3) or a failing test if it is not visual.
  Find the root cause; the prototype then shows the fixed behaviour.
- Too vague to design one screen: stop and return **one** question. Otherwise assume, and list the
  assumptions as open questions in the README.
- Work in the worktree the coordinator gave you. It already contains the newest `origin/develop` (base SHA in
  your prompt). Do not change the base.

Write `docs/design-mockups/<slug>-prototype/brief.md` (for the later agents, who see nothing of this
conversation): the request in one sentence, feature/bug, issue number, root cause (bugs), affected views,
view models, services, settings fields and files, acceptance criteria (each one testable: a view model
state, a metric value, a rendered window), assumptions, branch name and the base SHA. List the affected
files and areas completely: the coordinator compares new develop commits against this list to decide if the
approval still holds. Facts a fresh implementer needs; no narrative.

## 2. Build the prototype in the real app

Invoke the `impeccable` skill for every UI decision (layout, hierarchy, copy, motion, polish). Do not
draw art yourself: new or changed art (John's moods, icons, illustrations) comes from the Fable `artist`
agent into `docs/design-mockups/<slug>-prototype/art/`. Until it lands, wire a placeholder in its place;
if your prompt names no artist and the change needs new art, list it under "Art needed" in your report.

**The prototype must look exactly like the real app**, so build it in the app itself, never as a
hand-made copy (HTML, Figma-style drawings or a separate Avalonia project drift from the real look):

- Change the real views (`.axaml`) and view models in the worktree, using the app's existing styles,
  resources, cushions, buttons, pills and John's art. Only the new parts are new; the window chrome,
  layout grid, fonts, spacing and theme come from the app.
- Stub data and services for the new parts in memory (fake replays, a fake `Analyze`, a fixed `Clock`, as
  `DashboardFixture` and `ScreenshotTests` do). Never call a real AI endpoint or read the user's real
  replays and settings.
- **Features:** 3 structurally different variants (layout, hierarchy, primary affordance; not colours).
  **Bugs:** one variant is fine when the fix has one obvious shape. Switch variants with the
  `PROTO_VARIANT` environment variable (`A`, `B`, `C`) and, in the running app, a small floating switcher
  with ←/→.
- Every interaction must work when the app runs: open/close, type, save, pending, success, error, empty →
  populated, settings changes. Failure states get a toggle (for example `PROTO_FAIL=1`).
- Both window sizes work: 960×680 (the fold: what shows without scrolling) and 720 wide (narrow).
- Keep the prototype throwaway: when it is done, save the whole diff as
  `docs/design-mockups/<slug>-prototype/prototype.patch` (`git diff > …`), note in the README how to apply
  and run it (`git apply …`, then `dotnet run --project src/CouchDebrief.App`), and revert the source files
  so production paths stay clean until approval. The coordinator may ask you to apply it again for a live
  look.
- Also in `docs/design-mockups/<slug>-prototype/`: a `README.md` restating the request in one sentence,
  the variants with their screenshot links, and open questions.
- Realistic data (real-looking player names, scores, stat values), never a blank window unless the empty
  state is the point.

**Simplicity bar** (`PRODUCT.md`: players glance at it between matches): check every variant before
screenshotting.

- One primary action per window. One fix per game, not a wall of stats. Defaults over options. Fewer
  controls, states and words.
- No taglines, helper text or a label on every field. If something needs explanation, fix grouping, order,
  placeholder examples or the empty state instead. John's lines carry the personality, not the chrome.
- Accessible anyway: `AutomationProperties.Name` on icon-only controls, keyboard focus order, readable
  contrast, confirmation before anything destructive.

**Motion.** State changes animate with Avalonia `Transitions` (opacity and `RenderTransform` only,
80–440 ms, nothing loops except a pending indicator, never delay input). See [motion.md](motion.md).
Headless screenshots cannot show motion, so describe each animation in one line per flow in the README.

## 3. Screenshot every stage of every interaction

Write a throwaway headless test class (in the prototype patch, for example
`tests/CouchDebrief.Tests/Prototype<Slug>Stages.cs`) on the pattern of `ScreenshotTests.cs`: for each
variant and flow, set the view model to each stage (idle → focus → pending → success → error/validation →
empty, as they apply) and render the real window at 960×680, 720 wide and, where content runs below the
fold, a tall full-page size. Write PNGs to
`docs/design-mockups/<slug>-prototype/screens/<variant>/<flow>-<nn>-<stage>-<size>.png`. Run it with an
explicit filter and confirm it matched tests:

```powershell
dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~Prototype<Slug>Stages"
```

Look at a few shots yourself: a broken layout wastes the user's review. Screens stay out of git except the
chosen variant's (`screens-chosen/`).

## Report (your final message)

Short, no prose beyond this:

- How to run the prototype live (the `git apply` and `dotnet run` commands, `PROTO_VARIANT`).
- Variants, one line each.
- Open questions.
- Screenshot paths **grouped by variant, in stage order** (absolute paths), so the coordinator can send
  them without opening anything.
- Last line: "App: none left running" (you stopped every Couch Debrief process you started).

## Tweak rounds

The coordinator may message you with the user's tweaks. Apply the patch, change it, re-capture only the
changed flows, save the patch again, revert, and report the same way (only the new paths).

## New base (develop moved and touched the same code)

The coordinator sends the new commits and a new base SHA. The branch is already rebased. Read what the
commits changed, rebuild the affected variants on the new base, update the base SHA and the affected list
in `brief.md`, re-capture all flows, and report as for the first round.

## Finalize (only when the coordinator says the user approved)

The coordinator has written `## Decision (<date>)` into the README. Re-capture the chosen variant into
`screens-chosen/` (these are committed); delete the other variants' screens. Make sure `brief.md` matches
the decision (chosen variant, final behaviour). Report the `screens-chosen/` paths.
