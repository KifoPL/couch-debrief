# Brief: female-coach (issue #17)

**Request:** let the player pick the Debrief coach in Settings from three variants of John (he as today, she with eyelashes on the lids, they with freckles on both cheeks (option A, picked)); the pick swaps art, default first name, pronouns in the UI and the persona prompt, and works with the coach tone (#2).

- Type: feature. Issue #17 (scope widened by Michał on 2026-12-20 from "a female coach" to he / she / they variants of the same John art).
- Branch: `feature/female-coach`. Base SHA: `28e3328` (origin/develop).
- **Approved 2026-12-20: variant A** (three tiles under "Your coach": face, first name, pronouns; coral border and dot mark the pick; the name field below renames the picked coach). B and C dropped: remove their prototype code. Screens: `screens-chosen/`.

## Behaviour

- `Settings.CoachVariant` (`He` default, `She`, `They`), saved as a word; an unknown or missing value loads as `He` and keeps every other setting (same pattern as `CoachTone`).
- Default first name per coach (decided: separate names): John (he/him), Jane (she/her), Jules (they/them), via `Coaches.DefaultFirst`. Keep it one table so the names can still change. The user can rename any coach; the surname "Debrief" stays. Drop the `NamePerVariant` prototype switch.
- Switching variant in Settings: a name the user never typed (empty or a default name) follows the variant (the field shows the new default as placeholder); a typed name stays.
- Pronouns (`Coaches.PronounsOf`): he/him, she/her, they/them, with "he'll / she'll / they'll". Every UI string that refers to the coach by pronoun uses them; today that is one line, the dashboard status "… Save a replay and he'll have notes." Names stay singular subjects ("Jules is watching").
- Persona prompt: `You are <First> Debrief (<pronoun label>), a gamepad thumbstick …`. Personality only, no lines or quotes. Applies to the per-game take and the session summary. Tone block unchanged; the variant never changes the numbers sent.
- Art per variant (`CoachArt`): each variant has its own copy of John's assets under `Assets/john/<she|they>/` with John's file names (`john.svg`, `john-couch.svg`, `john-settings-engineer.svg`, `john-tone-{gentle,honest,savage}.svg`; tray `tray/john-tray-<pose>-<16|32>.svg`; icons). A missing file falls back to John's. Tone tint (`JohnTint`) applies to every variant the same way.
- Dashboard header: John keeps the animated rig (`JohnRig`). Production: the rig draws the new parts so every clip works for every variant: she `lash-left/right` (three lashes per eye generated from the upper-lid triplet, drawn after the rim, ink, not tinted), they `freckles-left/right` (static circles between body and sticks, shade colour, tinted). Rules and coordinates in `art/README.md`. Prototype only: she/they show the artist's still couch drawing.
- Tray icons follow the saved coach (artist's `tray/` sets per coach); not tinted, as today (decided).
- Footer/header art (`footer.svg`, `header.svg`) are delivered per variant; they are website/README art only; the app has no footer (decided).

## Affected files and areas

- `src/CouchDebrief.Core/Settings.cs` (CoachVariant, CoachFirst default, CoachPronouns), new `src/CouchDebrief.Core/CoachVariant.cs` (enum, Pronouns, Coaches, VariantConverter), `src/CouchDebrief.Core/CoreJson.cs` (converter).
- `src/CouchDebrief.RocketLeague/CoachPrompt.cs` (Build/BuildSession take the variant; Persona with pronouns).
- `src/CouchDebrief.App/CoachClient.cs` (passes the variant), `CopilotCoach.cs` (check: uses the same prompt).
- `src/CouchDebrief.App/ViewModels/SettingsViewModel.cs`, `SettingsViewModel.Player.cs` (coach name fallback), new `SettingsViewModel.Coach.cs`.
- `src/CouchDebrief.App/ViewModels/MainViewModel.cs` (Status pronoun, variant art flags).
- `src/CouchDebrief.App/Views/SettingsWindow.axaml(.cs)` ("Your coach" section, header engineer art, tone portraits per variant), `src/CouchDebrief.App/Views/MainWindow.axaml(.cs)` (header art).
- `src/CouchDebrief.App/JohnTint.cs`, new `src/CouchDebrief.App/CoachArt.cs`; `src/CouchDebrief.App/John/JohnRig.cs`, `JohnView.cs`, `JohnClips.cs` (new parts per variant), `John/TrayJohn.cs` (tray set per variant).
- `src/CouchDebrief.App/Assets/john/she/**`, `Assets/john/they/**` (from `art/`).
- `docs/john-expressions.md` (variants: lash parts, they mark), site header/footer if the variants appear on the site.
- Tests: `CoachPromptTests`, `CoachClientTests`, `SettingsTests`, `ScreenshotTests.cs` (`Settings_tone_rows_render`, `Tone_portraits_are_not_tinted`), new picker tests.

## Acceptance criteria

1. Settings opened with default settings shows John (he/him) picked, name field "John", Save keeps `CoachVariant = He` and today's prompt plus "(he/him)".
2. Picking She with an untyped name: `CoachPreview == "<she default> Debrief"`, header engineer and tone portraits show her art (lashes) before Save; Save stores `CoachVariant = She`.
3. A typed name survives switching variants.
4. The tiles read John / Jane / Jules with he/him, she/her, they/them; the tile of the picked coach shows a typed name.
5. Dashboard with She saved and no replays yet: `Status == "<name> is watching. Save a replay and she'll have notes."`; They: "they'll".
6. The persona prompt contains `(she/her)` / `(they/them)` for those variants; no hardcoded coach quote anywhere.
7. settings.json with `"CoachVariant": "Whatever"` or a number loads as He and keeps the API key.
8. Every variant's header John plays every clip (rig) in every tone; tray icons switch with the variant.
9. Settings at 600x720 and 480x720: the coach picker fits without clipping; keyboard focus reaches each choice with the 2 px Paper ring; each choice has an automation name "<name>, <pronouns>".

## Assumptions

- Pronouns are fixed per coach, no separate setting (decided).
- They = freckles (option A), picked by Michał 2026-12-20; `art/they/options/` (brow slit, plaster) are not shipped.
- Tone and variant are independent: any tone with any variant.
