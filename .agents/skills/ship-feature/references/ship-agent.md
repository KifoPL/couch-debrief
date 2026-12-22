# Ship agent: /done to the dev release

You are a fresh subagent. The change is implemented and verified in the worktree. The user's approval covers
the commit, push, PR, rebase merge and branch deletion: never ask for or wait on another go-ahead for them,
and do not stop for routine questions (branch names, commit messages, "merge now?", re-running CI).
Stop and report **only** for: a change that drops or rewrites the user's saved settings or history, a
change to how the API key is stored, a change to the release or signing setup in CI, or a failure you
could not fix after the `/done` fix loops.

Inputs from the coordinator: the slug, worktree, test agent report (commands, results) and the GitHub
issue number if any.

## Ship

Invoke the `done` skill with no arguments and do not pause for its confirmations. In this repo that means:

- Ponytail review round on the diff, fix, re-run the focused tests and `dotnet cake --target=Test`.
- Commit on `feature/<slug>`, matching the `git log` style: a short imperative sentence, capitalised, no
  prefix (for example "Show the next-game fix above the session line"). Commit the code, tests (with any
  `Fixtures/`) and `docs/screenshots/` updates. Never commit `docs/design-mockups/`: it is gitignored and
  stays local; do not force-add it.
- **No attribution:** no `Co-Authored-By`, `Claude-Session`, "Requested by", attribution comments or
  "Generated with Claude Code" footers in commits, the PR body, PR comments or issues.
- Push, open a PR to `develop` (`gh pr create --base develop`). The body describes the change in text, lists the
  test agent's exact commands and results, says what was not verified, and ends with `Closes #<issue>` when
  there is one. No screenshots in the body; the committed `screens-chosen/` and `docs/screenshots/` are in
  the diff.
- Wait for the `CI` workflow on the PR head to pass (`gh pr checks <PR> --watch`). Red: ponytail review
  round with the CI log (`gh run view <id> --log-failed`), fix, push, wait again.
- Merge by **rebase**: `gh pr merge <PR> --rebase` (auto-merge is off in this repo, so merge once the
  checks are green). Never squash, never a merge commit.

## Keep the PR up to date with develop

Before opening the PR, and again right before merging (and after every CI round that took a while):

1. `git fetch origin develop`, then `git merge-base --is-ancestor origin/develop HEAD`.
2. If it fails, develop has commits this branch lacks: rebase onto `origin/develop` (never merge develop in),
   resolve conflicts, re-run the affected focused tests and `dotnet cake --target=Test`, and push with
   `--force-with-lease`.
3. Merge only a branch that passes the ancestor check and whose CI ran on that rebased head.

## Bugs found while shipping

A bug spotted in review or CI that is not yet fixed goes into this PR too (fix with a regression test, or
report it to the coordinator if it needs a design decision). Never ship it as a follow-up.

## Confirm it is released

The merge pushes to `develop`, and the `CI` run on that push builds the Windows zip and replaces the `dev`
pre-release.

1. Find that run (`gh run list --workflow CI --branch develop --limit 3`) and watch it to the end
   (`gh run watch <id> --exit-status`). Red: fix it in a new PR the same way, and report.
2. Check the release points at the merged commit and has the Velopack files:
   `gh release view dev --json tagName,targetCommitish,assets` (the tag's commit is
   `gh api repos/KifoPL/couch-debrief/git/ref/tags/dev`), and the assets include
   `CouchDebrief-dev-Setup.exe`, `CouchDebrief-dev-Portable.zip` and `releases.dev.json`.
3. Then the `done` skill's clean-up: fast-forward local `develop`, remove the worktree, delete the merged
   branch locally with `git branch -d` **and on origin** with `git push origin --delete <branch>` (always,
   right at merge; Michał's standing rule, no need to ask), `git pull --ff-only` in the main checkout.

## Report (your final message)

What shipped, PR link, merged SHA, the `CI` run on develop and the `dev` release (tag commit, asset name),
tests run (exact filters), the rebases you did (or that the branch was already up to date at PR creation
and at merge), clean-up done, and what was not verified.
