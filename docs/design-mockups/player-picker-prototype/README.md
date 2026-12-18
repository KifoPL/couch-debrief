# Prototype: player-picker (issue #6)

Show who John is coaching in Settings, with a "That's not me" picker, so Epic and console players (OnlineID 0) and fixed duos can fix a wrong or failed detection; and keep the detected player when Settings was open before detection finished.

## Run it live

```powershell
# from the repo root, on a checkout of 61a8bce
git apply docs/design-mockups/player-picker-prototype/prototype.patch
$env:PROTO_VARIANT = "A"        # A, B or C; Prev/Next in the Settings window, or ←/→
$env:PROTO_PLAYER = "looking"   # looking (detection lands 3 s after Settings opens), found, wrong, unsure, empty
dotnet run --project src/CouchDebrief.App
```

Made-up players only (no real replays, settings or AI; Save stays in memory). Settings opens by itself. Save, then reopen Settings from the main window to see the saved pick. Revert with `git apply -R docs/design-mockups/player-picker-prototype/prototype.patch`.

Re-capture: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypePlayerPicker"` (stages plus the two bug tests).

## The bug (stage 00)

`screens/00-bug/bug-tests.txt`: both reproduction tests failing on the unchanged base. An Epic player next to a Steam duo partner: the only candidate is the partner. Settings opened before detection, then Save: `PlayerId` comes back null. `bug-01-settings-no-player-*.png`: today's Settings, which says nothing about who is coached, so neither failure is visible or fixable. Root causes in `brief.md`. With the prototype applied, both tests pass.

## Variants

Players in the shots: Kestrel (Epic, OnlineID 0), nightowl_rl (Steam duo partner), Marrow, boost.goblin.

- **A, "You" row with an inline list.** A new first section "You": one cushion row with the name, "Epic · in 14 of 15 recent replays" and a quiet "That's not me" button. The button swaps the row for "Which one is you?" and a list of slim rows in the tone rows' shape (dot on the right, "Found automatically" tag); picking one closes it.
- **B, in the header.** No new section. The line under "Settings" becomes "John is coaching nightowl_rl." with a "That's not me" link; it opens a row of name pills (the period/tone pill shape) under the header. Lightest, but the pills show only names (platform and counts are in a tooltip).
- **C, a page of its own.** Same "You" row as A, but "That's not me" replaces the whole settings body with a "Which one is you?" page: larger rows with an initial disc, platform and counts, "Back" top right. Most room to tell players apart; the user leaves the settings to pick.

All three: "Picked by you" once picked by hand; picking the "Found automatically" one goes back to automatic; no clear winner opens the list by itself; Esc closes it.

## Stages

`screens/<variant>/<flow>-<nn>-<stage>-<size>.png`, sizes `600x720` (default Settings window), `480x720` (its minimum width), `600-full` (whole content).

- detect: 01-looking (Settings open, detection still running), 02-found (detection landed while open), 03-reopened-after-save (tone changed and saved; the player kept)
- notme: 01-found-wrong (detection picked the duo partner), 02-picker-open, 03-picked, 04-reopened (after Save: "Picked by you")
- unsure: 01-which-one (fixed duo, both in all 12 replays), 02-picked
- empty: 01-no-replays

## Motion (not visible in headless shots)

- A: the list fades in and rises 8 px over 200 ms (cubic ease-out); the row it replaces goes at once. Picking closes it at once.
- B and C: no motion (pills and the page switch at once). Candidate for C: the page fades and scales 0.98 → 1 over 200 ms.
- Looking: a 3 px indeterminate coral bar (the one looping thing) under "John is looking for you in your replays…". Headless renders its first frame, so the bar is not visible in the shots.

## Open questions

1. Which variant: A (inline), B (header pills) or C (own page)?
2. Key for OnlineID-0 players: the Epic account id from the replay's network data (stable across renames, slower to read), or the in-game name (fast, breaks on a rename)? Assumed: Epic id, name as fallback.
3. Who goes in the list: players in at least 2 of the newest 15 replays, at most 6 (assumed)? Or also a typed name for someone not in the list?
4. After a new pick: clear the history and re-read all replays for the new player (assumed), or only apply to new games?
5. Should John say something about the pick in his line (organic, from the AI or local lines), or stay silent (assumed)?
6. Show the player on the main window too (for example in the empty state when nobody is found), or Settings only (assumed)?

## Decision (2026-12-18)

- Michał approved **Variant A** ("You" row at the top of Settings, "That's not me" opens an inline "Which one is you?" list below it) with no tweaks.
- Open questions, accepted as the proposed defaults (posted with the variants, no objection):
  1. Players with OnlineID 0 are keyed by the Epic account id from the replay when present, with the in-game name as fallback.
  2. The list shows players seen in at least 2 of the newest 15 replays, at most 6. No free-text name entry.
  3. After a new pick, clear the history and re-read the replays for the new player.
  4. John says nothing about the pick.
  5. The player is shown only in Settings, not on the main window.
- Both bugs from the issue are fixed: OnlineID 0 players are found, and Settings opened before detection keeps the detected PlayerId on Save (Save builds on the app's current settings; an open Settings window updates when detection lands).
- Base SHA: 61a8bce (check main again before implementing).
