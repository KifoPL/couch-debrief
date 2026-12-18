# Prototype: release-packaging (issue #11)

Ship Couch Debrief as a Velopack installer plus a portable zip, versioned from git tags on GitHub Releases, and offer "Update and restart" in the app when a newer release is out. Most of the work is CI and build (see `brief.md`); this prototype covers the only UI: the update offer and a Version line in Settings.

## Run it live

```powershell
# from the repo root, on a checkout of 37622a6 (or 9a4fc39)
git apply docs/design-mockups/release-packaging-prototype/prototype.patch
$env:PROTO_VARIANT = "A"     # A, B or C
$env:PROTO_FAIL = "1"        # optional: GitHub fails, as it will while the repo is private
dotnet run --project src/CouchDebrief.App
```

Fixture games and a fake GitHub (finds 0.4.0 after 1.2 s, downloads in about 3 s); no real replays, settings or network. The switcher (bottom right): ←/→ (or the arrow keys) switch variants; "Start the app again" reruns the start-up check; "Next stage" steps through checking → found → downloading 42% → ready → download failed → check failed → up to date; "GitHub: …" toggles failure. "Update and restart" fakes the restart: the app comes back as 0.4.0. Settings (header button) shows the Version section. Revert with `git apply -R docs/design-mockups/release-packaging-prototype/prototype.patch`.

Re-capture: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeReleasePackagingStages"` (writes `screens/<variant>/` and `screens/settings/`; copy C and settings into `screens-chosen/`).

## Variants

- **A. Bar when ready.** Nothing shows while checking or downloading: the update downloads quietly in the background. Once it is ready, one bar pinned to the bottom of the window: John's icon, "Version 0.4.0 is ready.", "Later" and the primary "Update and restart". The dashboard never moves. Failures stay silent (it tries again next start).
- **B. Header pill.** A pill beside Settings: "Update to 0.4.0" with a coral dot; a click downloads in place ("Downloading 42%" with a thin bar under it), then it turns into a coral "Restart to update". A failed download says "Update failed · Try again". Two clicks, always in the same spot.
- **C. John says it.** When John's bubble is free (no take, no session summary) he says "Update's out. Version 0.4.0." with "Update and restart" under it; one click downloads ("Downloading the update.", progress in the note and the bar) and restarts. Ready: "Update's ready. Version 0.4.0." Failed download: "The update didn't download." + "Try again". A take or the session summary always wins the bubble; the offer comes back after.

All three: a failed check never shows on the dashboard. Settings gets a "Version" section at the bottom (same in all variants): `Couch Debrief 0.3.2`, one status line, one link action, a bar while checking/downloading.

## Screens

Chosen variant C only (A and B screens dropped after the decision), re-captured on 37622a6 into `screens-chosen/`: `update-<nn>-<stage>-<size>.png` at `960x680` (the fold) and `720x680` (narrow), stages 01 checking, 02 update found, 03 downloading (42%), 04 ready to restart, 05 download failed, 06 check failed (private repo; dashboard unchanged), 07 up to date (dashboard unchanged); the Settings Version section as `settings-<nn>-<stage>-600-full.png`.

## Motion (not visible in headless shots)

- A: the bar settles in from below, fade + 8 px rise, 200 ms, cubic ease-out.
- B: the pill fades in over 200 ms when an update is found; the label swaps without motion; the thin bar fills with progress.
- C: John's line settles with the existing take animation only when he speaks an AI line; the update line swaps like his usual line, his face snaps (smug → watching while downloading → shocked on failure). The note's bar is determinate.

## Feedback (2026-12-18)

- Michał picked **variant C** at 11:29 UTC (not approved yet), with one tweak: drop "same couch" and the "There's a newer me" phrasing, which read too AI. John's lines are now plain and short, without jokes or wordplay: "Update's out. Version 0.4.0." / "Downloading the update." / "Update's ready. Version 0.4.0." / "The update didn't download." Variant C's screens were re-captured with this copy.

## Open questions

1. Portable zip: ship Velopack's own `CouchDebrief-win-Portable.zip` (self-updates like the installed copy) instead of today's Cake zip? Assumed yes; the Cake zip goes away.
2. While Rocket League is running, should the offer wait until it closes? A restart mid-session loses tonight's in-memory session list and summary (persistence is #4). Assumed: the offer shows anyway (the restart takes seconds and does not touch the game); alternative is to hide it while `GameRunning`.
3. C gives John fixed (non-AI) update lines (now plain copy, per the feedback). OK for app chrome?
4. A downloads in the background without asking (about 60–80 MB self-contained). Fine, or always ask first (B, C)?
5. "Later" (A) hides until the next start. Enough, or never show that version again?
6. Settings: add a "Check now" link when up to date or after a failed check? Assumed no (fewer controls); it checks on every start.
7. Dev builds: should installed dev builds also show the offer (dev channel → newer dev build)? Assumed yes, same UI, version shown with its `-dev…` suffix.
8. Version text in Settings shows `0.3.2` from Velopack when installed; a dev run from source shows the assembly version (`0.1.0-dev`). OK?

## Decision (2026-12-18)

Approved by Michał at 11:39 UTC: **variant C** with the plain copy from Feedback above.

- Installer: Velopack (current stable 1.2.161), per-user Setup.exe with Start menu and uninstall entries. Velopack's own portable zip replaces today's Cake zip.
- Versioning: pushing a tag `vX.Y.Z` builds that exact version and publishes a normal GitHub Release (Setup.exe, portable zip, Velopack release files). Pushes to main keep the rolling `dev` pre-release on a separate Velopack `dev` channel; dev versions are numbered from the last tag (next patch + `-dev.<date>.<run>`) so they always increase; no delta packages on dev.
- Auto-update ships now: check GitHub Releases on start; failures (private repo until launch) are silent on the dashboard. Code signing is out of scope (later issue).
- John's lines: "Update's out. Version 0.4.0." / "Downloading the update." / "Update's ready. Version 0.4.0." / "The update didn't download." + "Try again". A take or session summary always wins the bubble.
- Open questions answered with the defaults: (1) Velopack zip replaces the Cake zip; (2) the offer shows even while Rocket League runs; (3) fixed non-AI update lines are fine; (4, 5) not applicable to C; (6) no "Check now" link in Settings; (7) installed dev builds are offered newer dev builds; (8) a run from source shows the assembly version.
- Settings gets the Version section as prototyped.
- Base rebased onto origin/main 37622a6 (only landing-page animation changed: independent of the app UI).
- Merge only after Michał's written OK in the thread.

### Fixed along the way

- CI released any `v*` tag: a pre-release tag such as `v1.0.0-rc1` would have published a normal release on the `win` channel and reached stable installs. Now only plain `vX.Y.Z` tags trigger a release, and a manual run on any other tag fails.
- Dev versions took the newest `v*` tag, so `v1.0.0-rc1` won over `v1.0.0` and `v1.0.0-rc.1` broke the patch arithmetic. They now count on from the newest plain `vX.Y.Z` tag only.
- The portable zip's launcher is `Couch Debrief.exe` (named after `--packTitle`), not `CouchDebrief.exe`: README, the landing page and both release notes now say so.
- vpk added a Desktop shortcut by default; the decision is Start menu only, so Package passes `--shortcuts StartMenuRoot`.
- Headless UI tests failed about 1 run in 15 with "a different thread owns it" while the shared session set up a fresh app per test. The classes that render on it now share one xUnit collection and the session keeps one app for the run (`AvaloniaTestIsolationLevel.PerAssembly`): 0 failures in 30 full runs.
