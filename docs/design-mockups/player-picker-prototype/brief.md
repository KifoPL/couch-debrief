# Brief: player-picker

**Request:** Epic and console players have OnlineID 0, so auto-detection fails; show the detected player in Settings with a "That's not me" picker, and keep the PlayerId when Settings was opened before detection finished.

- Type: bug (two bugs) with a small UI feature
- Issue: #6
- Branch: `feature/player-picker`
- Base SHA: `61a8bce37419b8e1d3a715f04dfe2a388a050d59c7406124c577d4f7d45749be`
- Chosen variant: **A, "You" row with an inline list** (approved 2026-12-18, no tweaks; see README `## Decision (2026-12-18)`). Reference screens: `screens-chosen/`. The patch still contains B and C: implement only A and remove all B/C code.

## Root causes (reproduced on the base, `screens/00-bug/bug-tests.txt`)

1. **OnlineID 0 players can't be found.** `PlayerIdentity.Ids` skips every player whose OnlineID is `"0"`, and `ReplayAnalyzer.Analyze` matches the player only by OnlineID. An Epic player (OnlineID 0) is never a candidate: alone, detection returns null ("Couldn't find you in this replay." on every game, empty dashboard); with a Steam duo partner, the folder vote picks **the partner**, and every game is analysed from the partner's seat. Test: `An_epic_player_is_a_detection_candidate` (the only candidate left is `nightowl_rl`).
2. **Settings opened before detection drops the PlayerId.** `App.ShowSettings` builds `SettingsViewModel` from `_vm.Settings` of that moment; `SettingsViewModel.Save` emits `_original with { … }`. Detection (`App.AnalyzeAsync` / `BackfillAsync`) then saves `PlayerId` into `_vm.Settings` and to disk, but Save in the still-open window writes the stale copy back, `PlayerId = null`, to `_vm.Settings` and `settings.json`. Next start detects again (and, for Epic players or a fixed duo, fails or picks wrong again). Test: `Settings_opened_before_detection_keep_the_detected_player` (`Actual: null`).

## Affected areas and files

| Area | File | Change |
|---|---|---|
| Player key | `src/CouchDebrief.RocketLeague/PlayerIdentity.cs` | `Key(playerStat)`: OnlineID when not 0; otherwise the Epic account id from the network frames' `UniqueId` (prototype falls back straight to `"name:<Name>"`). `Ids` no longer drops 0; bots skipped. New `Candidate(Id, Name, Platform, Games, Of)` and `CandidatesAsync(folder)`: players in the newest 15 replays, seen in at least 2 (else everyone), most often first, at most 6. Platform from `PlayerStats[].Platform` (Steam, Epic, PlayStation, Xbox, Switch) |
| Analysis | `src/CouchDebrief.RocketLeague/ReplayAnalyzer.cs` | finds "me" with `PlayerIdentity.Key` instead of OnlineID only |
| Settings record | `src/CouchDebrief.Core/Settings.cs` | `PlayerName` (shown in Settings before any replay is read), `PlayerPicked` (picked by hand; detection never overrides it) |
| Settings VM | `src/CouchDebrief.App/ViewModels/SettingsViewModel.cs`, new `SettingsViewModel.Player.cs` | ctor takes `Func<Settings> current`; Save builds on `current()` and only writes player fields the user changed here. Player state: `Lookup` (Looking, Found, Unsure, NoReplays), `Players`, `Player`, `PickedByHand`, `PickerOpen`, `SetPlayers(candidates, detectedId, stillLooking)`, commands `NotMe`, `Choose`, `ClosePicker` (Esc). `PlayerChoice` (name, platform line, "Found automatically" tag) |
| Settings window | `src/CouchDebrief.App/Views/SettingsWindow.axaml`, `.axaml.cs` | A: new first section "You" (label), one `Border.who` row: name (Fredoka 17), muted line ("Epic · in 14 of 15 recent replays", prefixed "Picked by you · " after a manual pick), quiet "That's not me" button. The button swaps the row for "Which one is you?" (Fredoka 17) and slim `RadioButton.persona.player` rows (name, "Found automatically" tag on Seam, muted line, dot on the right), revealed with fade + 8 px rise over 200 ms (`SettingsWindow.Motion` off in headless tests). Looking: the row holds "John is looking for you in your replays…" and a 3 px indeterminate coral bar. No replays: one muted line. The header keeps "John Debrief is listening." Esc closes the list |
| App wiring | `src/CouchDebrief.App/App.axaml.cs` | `new SettingsViewModel(_vm.Settings, () => _vm.Settings)`; `LoadPlayersAsync` fills an open Settings window on open and again when detection lands; on Save with a new PlayerId: `History.SetPlayer(id)` and re-run the backfill for that player (prototype only resets the history) |
| History | `src/CouchDebrief.RocketLeague/GameHistory.cs` | unchanged API; a new pick clears games cached for the old player (existing `SetPlayer`) |
| Tests | `PlayerIdentityTests.cs`, `SettingsTests.cs`, `ScreenshotTests.cs`, `FakeReplay.cs` (OnlineID 0 player), new tests from the acceptance criteria | |
| Unchanged | `MainViewModel` (the "Couldn't find you in this replay." line stays), `CoachPrompt`, dashboard | |

Prototype-only (drop when implementing): `src/CouchDebrief.App/Prototype/Proto.cs`, the `_proto` path in `App`, `Variant`/`IsA`/`IsB`/`IsC`/`ProtoMode`/`StepVariant`, the floating switcher, the arrow-key handler, `tests/CouchDebrief.Tests/PrototypePlayerPickerStages.cs` (turn its A stages into a screenshot test), `internal` on `ScreenshotTests.Session`, and all B/C markup and members: the header `CoachingLine` WrapPanel and "That's not me" link, the pill picker (`playerB`), the C page (`ShowPickerPage`, `ShowSettingsBody`, Back button, initial discs, `PlayerChoice.Initial`, `PlayerInitial`). Keep `CoachingLine` only as the looking text. Keep `PrototypePlayerPickerBug.cs` as real regression tests (rename).

## Behaviour

1. Detection considers every human player; OnlineID-0 players are keyed by Epic account id (name as last resort).
2. Settings shows who John coaches: name, platform and "in N of M recent replays". While detection runs: "John is looking for you in your replays…" and a pending bar; when detection lands with the window open, it updates in place.
3. "That's not me" lists the players from the recent replays (most often first, the detected one tagged "Found automatically"); picking one closes the list and marks it "Picked by you". Picking the tagged one goes back to automatic. Esc closes without a change.
4. No clear winner (a fixed duo, both in every replay): "Which one is you?" with the list already open. No replays yet: "Save a replay in Rocket League and John finds you in it."
5. Save writes the pick (`PlayerId`, `PlayerName`, `PlayerPicked = true`). Without a pick in the window, Save keeps the app's current player, including one detected after the window opened. Cancel changes nothing.
6. A pick is never overridden by detection. A new player resets the history and re-reads the replays for them.

## Acceptance criteria

- P1: `PlayerIdentity.Key` returns the OnlineID for a Steam player and a non-null key for an OnlineID-0 player; `Ids`/candidates include the Epic player (`An_epic_player_is_a_detection_candidate`).
- P2: `ReplayAnalyzer.Analyze(replay, file, key)` returns metrics for an OnlineID-0 player (FakeReplay with OnlineID 0).
- P3: Settings opened with `PlayerId = null`, detection then sets it, Save after an unrelated change: saved `PlayerId` equals the detected one (`Settings_opened_before_detection_keep_the_detected_player`).
- P4: `NotMe` → `Choose(other)` → Save emits that `PlayerId`, `PlayerName`, `PlayerPicked = true`; reopening with candidates whose detected id differs still shows the pick.
- P5: `SetPlayers(candidates, null)` with a tie: `Lookup == Unsure`, `PickerOpen == true`; with no candidates: `NoReplays`.
- P6: Choosing the "Found automatically" row sets `PickedByHand = false`; Save writes `PlayerPicked = false`.
- P7: The chosen variant renders every stage at 600x720, 480x720 and full height with no text cut off (headless test on the pattern of `PrototypePlayerPickerStages`).
- P8: Existing tests stay green.

## Decided (2026-12-18)

- Variant A, no tweaks.
- OnlineID-0 players: Epic account id from the replay's network data (`UniqueId` → `remote_id.Epic`) when present, in-game name as fallback.
- List: players in at least 2 of the newest 15 replays, at most 6. No free-text name entry.
- A new pick clears the history and re-reads the replays for that player (re-run the backfill).
- John says nothing about the pick; the player shows only in Settings, not on the main window.
- The Settings window keeps its sizes (600x720 default, 480 min width).
- Base SHA unchanged at approval: 61a8bce (check main again before implementing).
