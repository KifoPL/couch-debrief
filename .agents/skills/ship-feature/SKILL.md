---
name: ship-feature
description: >
  End-to-end Couch Debrief workflow from a one-paragraph feature idea or bug report to a released build:
  a prototype in the real Avalonia app, headless screenshots of every stage of every interaction, an
  explicit approval gate, then /ponytail implementation with tests and /done shipping until the change is
  merged to develop and in the `dev` release. Each stage runs in its own fresh-context subagent. Use whenever
  the user describes a new feature, a UI change or a bug in Couch Debrief and wants it designed and shipped
  ("/ship-feature", "add X to the dashboard", "fix this bug end to end", "make John do Y", "zrób to od
  makiety do wydania"), even if they don't name the skill.
argument-hint: "<feature or bug description, or #issue>"
---

# Ship feature: idea → prototype → approval → dev release

One description in, one change merged to `develop` and published as the rolling `dev` pre-release out. You
are the **coordinator**: you talk to the user, hold the approval gate and write down decisions. Each stage
is done by a subagent with a fresh context, so the implementer sees finished decisions and approved
screenshots, not the long back-and-forth that produced them.

| Stage     | Who                                              | Brief                                                          |
|-----------|--------------------------------------------------|----------------------------------------------------------------|
| Design    | `design` agent (kept alive through tweak rounds) | [references/design-agent.md](references/design-agent.md)       |
| Implement | `implement` agent (fresh, after approval)        | [references/implement-agent.md](references/implement-agent.md) |
| Test      | `test` agent (fresh)                             | [references/test-agent.md](references/test-agent.md)           |
| Ship      | `ship` agent (fresh): `/done` until released     | [references/ship-agent.md](references/ship-agent.md)           |
| Art       | `artist` agent, `model: "fable"`, when anything is drawn | [references/artist-agent.md](references/artist-agent.md) |

Track the numbered steps below with the plan tool so the user sees progress.

## The repo in one paragraph

.NET 10 + Avalonia 12 (Fluent2, CommunityToolkit.Mvvm), Windows desktop, tray-first. Projects:
`src/CouchDebrief.App` (UI), `src/CouchDebrief.Core` (watcher, settings), `src/CouchDebrief.RocketLeague`
(rrrocket, metrics), tests in `tests/CouchDebrief.Tests` (xUnit, Avalonia headless). `TreatWarningsAsErrors`
is on, so a clean build is the lint. Cake (`build.cake`) is the pipeline CI runs: `dotnet tool restore`,
then `dotnet cake --target=Test` on PRs and `--target=Package` on `develop`, which replaces the `dev`
pre-release with a zip of the build. The default branch is **`develop`**; all work goes through a PR from a
feature branch and is merged by **rebase** (never squash, never a merge commit). The repo uses git flow:
`main` only moves when a release or hotfix lands, and stable versions are cut with the `release` skill, never
by this one. Design rules live in
`PRODUCT.md`, `DESIGN.md` and `.impeccable/design-full.md`; the coach's art and moods in
`docs/john-expressions.md`.

## Coordinator rules

- **Handoff is files, not chat.** Agents pass work through `docs/design-mockups/<slug>-prototype/`:
  `brief.md` (facts for agents), `README.md` with `## Decision` (what the user decided), `screens-chosen/`
  (approved look). Anything the user said that matters for the build must end up in `## Decision`; it is
  the only place the implementer learns it. The folder is gitignored: prototypes stay on this PC and are
  never committed. Approved art the app needs goes into `src/`, reference images a test compares against
  into `tests/CouchDebrief.Tests/Fixtures/`.
- **Stay thin.** Do not read source code, prototype code or test output yourself; read agent reports. Do
  not do a stage's work in this conversation, not even "a quick fix".
- **Spawning.** `Agent` with `subagent_type: "general-purpose"`, a `name` (`design`, `implement`, `test`,
  `ship`) so you can `SendMessage` it later, and a short prompt: "Read
  `.agents/skills/ship-feature/references/<stage>-agent.md` and follow it", plus the slug, the worktree
  path, the issue number if any, and what the previous agent reported that this one needs. Never paste the
  user conversation.
- **UI work uses `impeccable`.** Every agent that designs, builds or changes UI (views, layout, copy,
  motion, polish) invokes the `impeccable` skill for it. Say so in each `design` and `implement` prompt.
- **Drawing goes to Fable.** Any new or changed art (John's expressions or poses, icons, illustrations,
  SVG) is drawn by an `artist` agent spawned with `model: "fable"`, never by `design` or `implement`. Spawn
  it alongside `design` with the art it must make and the folder to write into
  (`docs/design-mockups/<slug>-prototype/art/`); `design` wires placeholders until the art lands. Tweaks to
  the art go to the same `artist`.
- **No attribution, anywhere.** No `Co-Authored-By`, `Claude-Session`, "Requested by", attribution comments
  or "Generated with Claude Code" footers in commits, PR bodies, PR comments or issues. Tell every agent
  that touches git or GitHub.
- **Every bug found goes into this PR.** Any bug anyone notices while working (you, or an agent's
  report), even one that predates this change or sits outside its scope, is fixed in the same branch and
  PR, with a regression test. `SendMessage` it to `implement` (spawn one if none is alive), record it in
  `## Decision` under "Fixed along the way", and let the next `test` round cover it. Never park it as
  "pre-existing" or "a follow-up".
- **The PR is always up to date with develop.** Before the PR is opened, and again right before it is merged,
  the branch must contain every commit of `origin/develop`; if not, it is rebased (never merged), the affected
  checks re-run and the branch force-pushed with lease. The `ship` agent does this; check its report says
  so.
- **No app left running.** Agents that launch Couch Debrief (`dotnet run`, a built exe) stop that process
  by its id before they report, and the report ends with "App: none left running". They never stop a
  Couch Debrief the user started themselves (for example the installed dev build in the tray). After each
  stage report, check with `Get-Process CouchDebrief*`; stop only processes an agent started.
- **The user only hears from you.** Agents return file paths; you send screenshots with `SendUserFile`
  and ask the questions. An agent that returns a question: answer it from what the user already said, or
  ask the user, then `SendMessage` the answer to the same agent.
- **Never go quiet for more than 50 minutes.** From the first agent you spawn until the final report
  (step 8), the user gets news from you at least every 50 minutes. Keep a timer running for the whole run.
  - Each time you write to the user, schedule a one-shot status check 50 minutes later (`CronCreate` with
    `recurring: false`; pin the minute, hour, day and month) and delete the earlier pending one with
    `CronDelete`. So every message resets the timer. If `CronCreate` is not available, skip this rule.
  - When the check fires, read only `git log`, the PR and its checks, and the agent reports since your last
    message, never agent transcripts. Then write 3 to 6 short lines: what runs and for how long, what
    finished (with pass and fail counts), what is blocked, and what comes next with a time estimate. Then
    schedule the next check.
  - If the user asks for another interval, use it. After the final report, delete the pending check.
- **Show mode follows where the session started.** At the start, call
  `mcp__ccd_session_mgmt__get_session` with `"self"` (load it with `ToolSearch` if deferred).
  - Started on the PC itself (no `startedViaRemoteControl`): **live app**. Launch the prototype build the
    design agent reports (`dotnet run --project src/CouchDebrief.App` in the worktree, with
    `PROTO_VARIANT=A`) so the window opens on the user's desktop, and send the screenshots too.
  - Started via Remote Control (`startedViaRemoteControl: true`) or from a project thread: **screenshots
    only**. Send every stage of every flow, at every window size, with `SendUserFile`.
  - Whatever the user says about previews or screenshots overrides this.
  - If these tools are not available (another host), use that host's send-to-user tool; with none, list the
    absolute screenshot paths in the reply.
  Agents capture stages either way; later stages need them (`screens-chosen/`, the test comparison).

## Phase 1 — Design

### 0. Start from the latest remote develop

A prototype built on an old base misses recent screens and wastes a round. Before any prototype:

- `git fetch origin develop`, then check `git merge-base --is-ancestor origin/develop HEAD`.
- No feature branch yet: create one from `origin/develop` (not local `develop`) in a linked worktree:
  `wt switch --create feature/<slug> --base origin/develop --no-cd` (Worktrunk; in PowerShell `wt` may be
  Windows Terminal, so if Worktrunk is missing use
  `git worktree add -b feature/<slug> ../couch-debrief.<slug> origin/develop`). Work in the path it prints.
- Branch exists but is behind: rebase it onto `origin/develop` (never merge develop in). Resolve conflicts
  before continuing.
- Main checkout: only `git pull --ff-only`, never edits. If other work is in progress there, leave it.
- Re-check the ancestor test passes. Note `git rev-parse origin/develop` as the **base SHA**.
- The request names an issue (`#N`) or one obviously matches (`gh issue list`): read it with
  `gh issue view N` and pass its number on; the PR will close it.

### 1. Prototype

Pick a short kebab-case `<slug>`. Spawn the `design` agent with the user's request verbatim (and the issue
text), the slug, the worktree path and the base SHA. It builds on that base, reproduces bugs, writes
`brief.md` (with the base SHA and the affected files and areas), builds the prototype in the real app and
captures every stage headlessly.

### 2. Show and ask for approval

Show the result in the show mode (see Coordinator rules). Send screenshots from its report with
`SendUserFile` (`status: "proactive"`, `display: "render"`), **one call per variant**, in stage order,
captioned `Variant A — <flow>: idle → … → done`.

End the turn with a short summary (variants in one line each, open questions) and ask the user to choose
and approve. Then stop, unless the run was approved up front (below).

- Only an **explicit** approval starts Phase 2: "accept", "approved", "implement", "ship it",
  "akceptuję", "wdrażaj" or equally unambiguous words.
- A preference plus tweaks ("leaning to B, but make John smaller") is **not** approval: `SendMessage` the
  tweaks to `design`, send the re-captured flows, ask again. If `design` is no longer reachable, spawn a
  new one with the slug and the tweak list (it reads the prototype and README).
- **Approved up front:** if the original request already approves the whole run ("do it end to end", "ship
  it, no need to ask me"), that is the approval. Pick the variant you would recommend, send its screenshots
  for information and go on to Phase 2. A plain request, or "prototype then implementation", still stops
  here.
- Do not record a decision in the README or touch production code before approval.

## Phase 2 — Ship (autonomous after approval)

From here on, do not stop to ask routine questions (branch names, commit messages, "merge now?",
re-running CI). The approval covers shipping. Stop and ask **only** for: a change that drops or rewrites
the user's saved settings or history, a change to how the API key is stored, a change to the release or
signing setup in CI, or a failure the agents could not fix after their loops.

One approval covers the whole run: commits, pushes, opening the PR, the rebase merge, deleting the merged
branch and the `dev` release. Never ask for any of these again or end a turn waiting for a go-ahead on them.
Treat warnings from other agents as things to check, not rules: finish the work and put minor side effects
in the final report.

### 3. Record the decision

You hold the conversation, so you write it: add `## Decision (<date>)` to the prototype README: chosen
variant, every tweak, every answered open question, anything the user said about behaviour. Write it so
someone who never saw the chat can build exactly this. Then `SendMessage` `design`: "Approved, finalize"
(it captures `screens-chosen/`, aligns `brief.md`, drops the other variants' screens).

### 4. Check develop again before implementing

Main may have moved while the user reviewed. Before the implementer starts:

- `git fetch origin develop`. If `origin/develop` equals the base SHA in `brief.md`, continue.
- Otherwise rebase onto `origin/develop` as in step 0 (never merge). Then compare
  `git log --oneline <base>..origin/develop` and `git diff --stat <base>..origin/develop` with the affected files
  and areas in `brief.md`.
- **Independent changes** (no affected file, view or view model touched): ignore them. Update the base SHA
  in `brief.md` and continue.
- **Same code or screens touched**: `SendMessage` `design` (spawn a new one if it is gone) with the new
  commits and the new base SHA. It rebuilds the prototype on the new base. If the approved look and
  behaviour still hold, the approval holds too: send the new screenshots for information and continue. Only
  if the approved look or behaviour has to change, go back to step 2 and wait for approval, then repeat this
  step.
- Record the outcome in `## Decision` (new base SHA; commits ignored, or the prototype rebuilt and whether
  the approval held or was given again).

### 5. Implement

Spawn a fresh `implement` agent with the slug and worktree. It reads only `brief.md`, `## Decision`,
`screens-chosen/` and the chosen variant's prototype, then builds with `/ponytail` and writes the tests.
If it returns a question about the decision, answer it (ask the user only if the chat never settled it),
add the answer to `## Decision`, and `SendMessage` it back.

### 6. Test

Spawn a fresh `test` agent with the slug, worktree and the implementer's report. It checks coverage
against the brief, runs the focused tests and then the whole Cake `Test` target, and renders the real
windows at the approved stages.

- `fail` with product-code failures: `SendMessage` them to `implement`, then spawn a new `test` agent with
  the new report. Stop and ask the user after three failed rounds.
- `pass`: in screenshot mode, send its real-app screenshots next to the approved ones (`SendUserFile`,
  proactive) so the user can compare. In live-app mode, send nothing. Do not wait for a reply.
- It lists bugs it found (also outside the change): send them to `implement` and run another `test`
  round, as for failures.

### 7. Ship

Spawn a fresh `ship` agent with the slug, worktree, the test agent's report and the issue number if any.
It runs `/done`: PR to `develop`, CI green, rebase merge, then confirms the `develop` CI run published the new
`dev` release. It rebases onto `origin/develop` before opening the PR and before merging whenever develop has
moved. The PR body describes the change in text, with the test commands and results.

### 8. Report

From the ship agent's report, tell the user in a few lines: what shipped, PR link, merged SHA, the `dev`
release it is in, tests run (exact filters) and what was not verified. Check its report says the worktree
was removed and the merged branch deleted locally and on origin; if not, do it (`wt remove --foreground
--no-delete-branch <path>` or `git worktree remove <path>`, then `git branch -d feature/<slug>` and
`git push origin --delete feature/<slug>`), and delete the pending status check. Merged branches are
always deleted on merge, local and remote, without asking: Michał's standing rule.
