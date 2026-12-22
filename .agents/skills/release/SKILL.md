---
name: release
description: >
  Cut a stable Couch Debrief release with git flow: analyse everything merged to develop since the last
  vX.Y.Z tag, recommend patch, minor or major with reasons, draft the changelog entry, and after the
  user's OK run the release branch, the PR into main, the tag and the merge back into develop. Also
  handles hotfixes off main. Use whenever the user says it's time to release, asks what the next version
  should be, wants a changelog or a hotfix ("/release", "let's ship a version", "wydajmy nową wersję",
  "hotfix this into the last release"), even if they don't name the skill.
argument-hint: "[patch|minor|major|hotfix <description>]"
---

# Release: analyse → recommend → OK → release branch → main → tag → develop

`develop` is the default branch and takes every feature PR. `main` holds released code only: it moves
through a PR from `release/X.Y.Z` or `hotfix/X.Y.Z`, merged with a **merge commit**, and that merge commit
gets an annotated tag `vX.Y.Z`, or `vX.Y.Z-alpha.N` / `-beta.N` / `-rc.N` for a pre-release. The tag push makes the `CI` workflow build the Velopack installer and zip on
the stable `win` channel and publish the GitHub release, with this version's section of
`docs/changelog.md` as the notes (CI fails if the section is missing). A tag with a suffix is published as a
GitHub pre-release: stable builds' updater skips pre-releases, pre-release installs take both. The changelog
heading carries the full version, `## [0.1.0-alpha.1]`. A pre-release still bumps from the highest plain tag
(the next alpha of the same version raises only N); the branch is `release/X.Y.Z-alpha.N`. The docs site shows the same
changelog. Branch protection requires PRs and green CI on both `main` and `develop`.

Use the user's own `git` and `gh`, and a linked worktree (`wt switch --create <branch> --base <base>
--no-cd`, or `git worktree add` if `wt` misbehaves). Never commit on the main checkout. No AI attribution
in commits, PRs, tags or notes.

## 1. Analyse (no changes yet)

1. `git fetch origin --tags --prune`. Last release: the highest plain tag,
   `git tag --list 'v*' | grep -E '^v[0-9]+\.[0-9]+\.[0-9]+$' | sort -V | tail -1`. None means this is the
   first release; the range is then all of `origin/develop`.
2. If `origin/develop` has nothing new since that tag (`git log --oneline <tag>..origin/develop` empty),
   say so and stop.
3. Gather what changed: the PRs merged into `develop` since the tag's date
   (`gh pr list --base develop --state merged --search "merged:>=<tag date>" --limit 200 --json
   number,title,body,labels,files`), their linked issues, and `git log --oneline <tag>..origin/develop`
   for anything that bypassed a PR. Read the diff where a title doesn't make the effect clear
   (`git diff --stat <tag>..origin/develop`, then the files that matter).
4. Sort every change into one bucket, judged by what a player notices, not by lines changed:
   - **Breaking**: saved settings, history, API keys or replay data no longer load or are reset; a
     feature or setting is removed; Windows or hardware requirements rise; an installed build can't
     update itself to this one.
   - **Feature**: something new the player can see or do: a screen, a metric, a mode, a provider, a
     setting.
   - **Fix**: a bug fixed, wording, performance, visuals tidied.
   - **Internal**: CI, build, tests, docs, refactors, the website. Not in the changelog.
5. Recommend the bump: any Breaking → **major**; else any Feature → **minor**; else **patch**. While the
   major is 0, a breaking change bumps the minor instead, and 1.0.0 is the user's call, so ask whether it
   is time when the app looks feature-complete or a breaking change lands. The first release is 0.1.0
   unless the user says otherwise. If the user wants an alpha, beta or release candidate, use the suffix
   (`0.1.0-alpha.1`) rather than leaving it to the notes.
6. Draft the changelog section for `docs/changelog.md`:

   ```markdown
   ## [X.Y.Z] - YYYY-MM-DD

   One or two plain sentences on what this release means for a player.

   ### Added
   - What the player can now do, in their words (#PR).
   ### Changed
   - ...
   ### Fixed
   - ...
   ```

   Leave out empty headings and Internal changes. Write for players, not developers: no class names,
   file paths or library names.
7. Reply to the user with: the recommended version and bump, a short table of the changes per bucket
   with one line of reason each (the ones that decided the bump first), anything risky or unfinished on
   `develop` that should wait (a half-done feature, red CI on the last `develop` run, open PRs that look
   meant for this release), and the changelog draft. Ask for an OK on the version and the text. Wait for
   it: a release cannot be taken back once installs have updated.

## 2. Cut the release (after the user's OK)

That OK covers every step below, for a hotfix too: the PR into `main`, the merge, the tag, the merge back and
deleting the branch. Don't ask again. Stop only if the approved version or changelog text has to change, or
for a failure you can't fix.

1. Branch `release/X.Y.Z` off `origin/develop` in a worktree.
2. Insert the approved section into `docs/changelog.md` above the previous release (newest first, below
   the comment). Commit "Add the X.Y.Z changelog". Only release fixes go on this branch from now on.
3. Push and open a PR into `main` titled "Release X.Y.Z", body = the changelog section.
4. Wait for CI to pass (`gh pr checks <n> --watch`). A failure: fix it on the release branch, never on
   `develop` alone.
5. Merge with a merge commit: `gh pr merge <n> --merge --subject "Release X.Y.Z"`. Never rebase or squash
   into `main`.
6. Tag the merge commit and push the tag:
   `git fetch origin main && git tag -a vX.Y.Z origin/main -m "Couch Debrief X.Y.Z"`, then
   `git push origin vX.Y.Z`. Check the tagged commit is the merge commit before pushing; a pushed tag is
   public and is not moved.
7. Watch the tag's CI run (`gh run list --workflow CI --branch vX.Y.Z`, then
   `gh run watch <id> --exit-status`). Confirm `gh release view vX.Y.Z --json assets,body` lists
   `CouchDebrief-win-Setup.exe`, `CouchDebrief-win-Portable.zip` and `releases.win.json` and the body is
   the changelog section.
8. Merge back: open a PR `main` → `develop` titled "Merge release X.Y.Z back into develop" and merge it
   with `--merge` once CI passes. Conflicts (`develop` moved meanwhile): resolve them on a branch made
   from `origin/main` that merges `origin/develop`, keeping develop's newer code and the release's fixes,
   and PR that instead.
9. Clean up: remove the worktree (`wt remove --foreground --no-delete-branch <path>`), delete
   `release/X.Y.Z` (or `hotfix/X.Y.Z`) locally and on origin right after it merges, without asking (Michał's
   standing rule: merged branches are always deleted on merge), `git pull --ff-only` in the main checkout.
10. Report: the version, the release link, the tag commit, and that the next `develop` build will be
    `X.(Y+1).0-dev.*` on the dev channel.

## Hotfix

For an urgent fix to the released version when `develop` holds unreleased work:

1. Analyse only the fix: it is a **patch** of the highest tag. Confirm the version and changelog text
   with the user as in step 1.7.
2. Branch `hotfix/X.Y.Z` off `origin/main`, make the fix with a test, add the changelog section, PR into
   `main`, then steps 2.4–2.10 the same way. The merge back carries the fix into `develop`.
