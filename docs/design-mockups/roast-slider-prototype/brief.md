# Brief: roast-slider

**Request:** let the player set how hard the coach goes, from gentle (hype man) through honest to savage (trash talk), and feed that tone into the AI take prompt; the tone changes only the wording of the take, never the numbers.

- Type: feature
- Issue: #2 "Roast intensity setting (supportive to savage)"
- Builds on: #1 (merged, ac7f716), whose `CoachPrompt.Build(..., CoachTone tone)` already has the tone slot
- Branch: `feature/roast-slider`
- Base SHA: `ac7f716b8e21028653ef5195274a8dd5558ec44e71df592aabed5aea220c4855` (origin/main)
- Chosen variant: **B, personality rows in Settings, as in round 3** (approved 2026-12-18; see README `## Decision (2026-12-18)`). Reference screens: `screens-chosen/`. The prototype patch still contains A and C: implement only B and remove all A/C code (slider, `ToneValue`, `ToneSample`, the dashboard pills, `ShowTonePills`, `SetTone`, `Rethinking`, `HeroStale` and the `HeroTakes` change, the `stale` bubble style).

## Affected areas and files

| Area | File | Change |
|---|---|---|
| Tone enum | new `src/CouchDebrief.Core/CoachTone.cs` | `enum CoachTone { Gentle, Honest, Savage }`, moved out of `CoachPrompt.cs` so `Settings` (Core) can hold it |
| Settings record | `src/CouchDebrief.Core/Settings.cs` | new `CoachTone CoachTone { get; init; } = CoachTone.Honest;` stored as a string (`JsonStringEnumConverter<CoachTone>`); old files without it load as Honest |
| Prompt | `src/CouchDebrief.RocketLeague/CoachPrompt.cs` | remove the enum; persona block becomes tone-neutral ("No swearing, no slurs, nothing about the player's looks, family or life outside the game."); "Dry and teasing, never mean" moves into the Honest tone block; add Gentle and Savage tone blocks. Rules block and the user JSON (numbers) unchanged |
| AI client | `src/CouchDebrief.App/CoachClient.cs` | pass `settings.CoachTone` to `CoachPrompt.Build` |
| Settings VM | `src/CouchDebrief.App/ViewModels/SettingsViewModel.cs` | `Tone`, `IsGentle/IsHonest/IsSavage`, the three attitude descriptions; `Save` writes `CoachTone = Tone`; Cancel leaves the saved tone alone |
| Settings window | `src/CouchDebrief.App/Views/SettingsWindow.axaml` | B: three radio rows inside "Your coach": John portrait (64 px), tone name, one-line attitude description, a filled/hollow dot for the pick |
| Tone tint | new `src/CouchDebrief.App/JohnTint.cs`; `MainWindow.axaml` (JohnArt, JohnBlink), `SettingsWindow.axaml` (header) | swaps shell `#FF5B3A` and shade `#D43D22` in John's SVG per tone (Gentle `#FF8468`/`#E25C48`, Savage `#EE3D2A`/`#BC2618`, Honest unchanged), cached per asset and tone, bound as `Svg.Source` via a MultiBinding on (art path, tone) so it updates live. Not applied to the tone portraits or the icons |
| Settings header art | new `src/CouchDebrief.App/Assets/john/john-settings-engineer.svg` (from `art/`) | engineer John (hard hat, wrench) replaces `john.svg` in the Settings header, tinted by the tone being picked |
| Tone art | new `src/CouchDebrief.App/Assets/john/john-tone-gentle.svg`, `-honest.svg`, `-savage.svg` (from `docs/design-mockups/roast-slider-prototype/art/`), `docs/john-expressions.md` | head/bust portraits off the couch: Gentle adoring (hearts, blush), Honest scrutinising (monocle), Savage furious (censored-symbol mouth) |
| Main VM | `src/CouchDebrief.App/ViewModels/MainViewModel.cs` | no tone logic; `Settings.CoachTone` (already raised with `Settings`) drives the tint binding. A new tone applies from the next take; the current take is not redone |
| Main window | `src/CouchDebrief.App/Views/MainWindow.axaml` | JohnArt and JohnBlink take their `Source` from the `JohnTint` MultiBinding (art path, `Settings.CoachTone`) |
| App wiring | `src/CouchDebrief.App/App.axaml.cs` | nothing beyond the existing Settings save (which sets `_vm.Settings`, so the tint updates live) |
| Expressions doc | `docs/john-expressions.md` | add the tone portraits, the engineer and the tone tints (from `art/README.md`) |
| Ship-feature skill | `.agents/skills/ship-feature/` (SKILL.md, references, new `artist-agent.md`) | the user's edits (impeccable for UI, Fable artist for drawing); they ship in this PR |
| Tests | `tests/CouchDebrief.Tests/CoachPromptTests.cs`, `CoachClientTests.cs`, `CoachTakeTests.cs`, `ScreenshotTests.cs`, a settings round-trip test | see acceptance criteria |
| Unchanged | `GameNotes.cs`, `CoachLine.cs` (John's local lines), `Dashboard.cs`, all metrics | the tone never touches numbers or local lines |

Prototype-only (drop when implementing): `src/CouchDebrief.App/Prototype/`, `Variant`/`IsA`/`IsB`/`IsC`, `ProtoMode`, `Fail`, the floating switcher, `AddEntry`, the `OnKeyDown` override, `tests/CouchDebrief.Tests/PrototypeRoastSliderStages.cs`, `internal` on `ScreenshotTests.Session`.

## Behaviour

1. Three tones, default Honest (today's behaviour, so nothing changes for existing users).
2. The tone only swaps the last block of the system prompt. The rules and the stats JSON are identical for every tone. No example phrases anywhere; the issue's phrases must not appear in code, prompts, UI or tests.
3. Every tone: no swearing, no slurs, nothing about looks, family or life outside the game. Savage mocks the play, not the person.
4. Settings, under the coach's name: three rows (portrait, name, attitude description), one picked. Save keeps it; the next game's take uses it. The current take is not redone.
5. John's colours follow the tone everywhere he appears in app windows (dashboard in every mood and blink, Settings header engineer). Live on Save; the Settings header previews the row being picked before Save. Tone portraits keep their own colours; tray and window icons are not tinted.
6. John's dashboard face still follows the result (proud/unimpressed), not the tone. Only the AI take follows the tone; John's local lines are unchanged.

## Tone blocks (prototype wording)

The tones are described by attitude only. No example phrases or quotes go in the prompt or the UI: the phrases in issue #2 only illustrated the range, and the AI writes every take in its own words for that game. The rules block adds: "Use your own words for this game; no catchphrases, memes or stock lines."

- Gentle: "Tone: gentle. You are their biggest fan: warm, encouraging, proud of anything that went right. Treat the mistake as a small step and the fix as an easy win. Never sarcastic."
- Honest: "Tone: honest. Dry and teasing, never mean. Say what went wrong plainly, the way a friend on the couch would."
- Savage: "Tone: savage. You are a ruthless rival on the couch: sarcastic, merciless about every mistake, unimpressed even by a win. Mock the play, not the person."

Row descriptions in Settings (what the tone is like, not a line John says): Gentle "Cheers you on, finds what went right, makes the fix sound easy." Honest "Says what went wrong, plainly. Dry, a little teasing." Savage "Roasts every mistake like a rival on the couch. Still never swears."

## Acceptance criteria (each testable)

- T1: `CoachPrompt.Build` for each tone ends with that tone's block; everything before it and the user JSON are identical across tones (extends `Only_the_tone_block_depends_on_the_tone`).
- T2: The persona block contains "No swearing" for every tone; no tone block or UI string contains a quoted example line (no `"` inside a tone block).
- T3: `CoachClient.AskAsync` sends the system prompt for `settings.CoachTone` (fake `HttpMessageHandler` captures the body).
- T4: `Settings` round-trips `CoachTone` through `Save`/`Load` as a string; a file without the field loads as `Honest`.
- T5: `SettingsViewModel` starts at the saved tone; picking a row and `Save` emits `Settings.CoachTone`; Cancel leaves it unchanged; the three rows are one radio group named for screen readers.
- T7: The chosen variant renders at 960×680, 720×680 and full height (main window) and 600×720, 480×720 and full height (Settings window) with nothing cut off (headless screenshot test).
- T8: Existing tests stay green.
- T9: `JohnTint.Load(asset, Savage)` contains `#EE3D2A` and no `#FF5B3A`; Honest returns the file unchanged; changing `Settings.CoachTone` changes the dashboard John's `Source` without reopening the window.

## Decided (2026-12-18)

Three tones; attitude descriptions (no "Hear him" button); Savage never swears; a new tone applies from the next game; only the AI take follows the tone; portraits only in Settings; the Settings header previews the tone before Save; the tint does not reach the icons. Base SHA unchanged at approval.
