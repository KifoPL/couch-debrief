# Prototype: female-coach (issue #17)

Pick your coach in Settings: John as he is (he/him), John with eyelashes (she/her) or John with freckles (they/them); the pick swaps the art, the default first name, the pronouns in the app and in the coach's prompt, and works with every coach tone.

## Run it live

```powershell
# from the repo root, on a checkout of 28e3328
git apply docs/design-mockups/female-coach-prototype/prototype.patch
$env:PROTO_VARIANT = "A"     # A, B or C
dotnet run --project src/CouchDebrief.App
```

Fixture data only (no real replays, settings or AI; Save stays in memory). Open Settings (top right) and pick a coach; the switcher at the top right of Settings (or ← / → outside a text field) changes the layout variant. Save, then press F5 in the main window to "save a replay": the fake coach answers after a moment. Revert with `git apply -R docs/design-mockups/female-coach-prototype/prototype.patch`.

Re-capture: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeFemaleCoachStages"`.

Art: the artist's finished she (eyelashes) and they (freckles, option A, picked by Michał) sets from `art/` are wired, copied to `Assets/john/she|they/` with John's file names (see `art/README.md`). A missing file would fall back to John's art with a marigold "art soon" tag; none is missing now.

## Variants

- **A, three tiles.** Under "Your coach", three tiles side by side: the coach's face, first name and pronouns; the coral border and dot mark the pick. The name field below renames the picked coach. Screens: `screens/A/`.
- **B, pronoun pills by the name.** No new block: the name field gets He / She / They pills beside it. The engineer in the header and the three tone faces turn into the picked coach, so the art previews the pick. Smallest change. Screens: `screens/B/`.
- **C, coach rows.** Three rows in the shape of the tone rows (face, "Jane Debrief", "she/her"); the picked row opens to rename it in place. No separate name field or hint. Screens: `screens/C/`.

All three: the header engineer and the tone faces follow the pick before Save; Save keeps it. The dashboard is the same for every layout (`screens/dashboard/`): the saved coach on the couch, their name, and "…she'll / they'll have notes".

Stages (`screens/<A|B|C>/pick-<nn>-<stage>-<size>.png`, sizes `600x720`, `480x720` (narrow), `600-full`): 01 opened (John), 02 keyboard focus on she, 03 she picked (untyped name follows: Jane), 04 they picked (Jules), 05 she renamed "Agnes" (a typed name stays when switching), 06 option (a): she picked with every coach named John.
Dashboard (`screens/dashboard/<he|she|they>-<nn>-<stage>-<size>.png`, sizes `960x680`, `720x680`, `960-full`): 01 watching with no replays yet (pronoun line), 02 the coach's take on a saved game.

## Motion (not visible in headless shots)

- Picking a coach: the border and dot switch to coral at once, and the header engineer and tone faces swap at once (no crossfade), as the tone rows do today.
- C: the picked row's name field appears at once (no height animation; it would push the tone rows).
- Dashboard: unchanged. In the prototype she/they sit as a still drawing; in production the rig draws `lash-*` (generated from the lid triplet) and the static `freckles-*` groups (`art/README.md`) so every clip plays for every variant.

## Open questions

1. **Layout:** A (tiles), B (pills by the name) or C (rows)?
2. **Names:** (a) keep "John" for all three variants, or (b) a name per variant (prototyped; flip `Coaches.NamePerVariant` to see (a), stage 06). Candidates for (b):
   - she: **Jane**, Joan, Jess (prototype: Jane)
   - they: **Jules**, Jo, Jamie (prototype: Jules)
   - he stays John.
3. Pronouns fixed per variant (assumed), or a separate pronoun choice?
4. Should a typed name follow when switching variant? Assumed: only an untyped (default) name follows; a typed one stays.
5. Header/footer art per variant (`art/<she|they>/header.svg`, `footer.svg`): for the website and README only (assumed; the app has no footer), or should the site let visitors flip between the three?
6. Tray icons follow the saved variant (assumed yes, artist delivered `tray/` sets), untinted like John's.
7. At 48 to 64 px (tiles, rows) the lashes and freckles are small; the name and pronouns carry the difference. Fine, or should the picker use larger faces (for example the 256 px base pose cropped to the face)?

## Decision (2026-12-20)

Approved by Michał ("osobne imiona, akceptuję"). Base SHA stays 28e3328 (origin/develop unchanged at approval).

- **Three coaches, all variants of the current John art.** he = John exactly as now; she = John + eyelashes on the eyelids (`art/she/`); they = John + freckles, option A (`art/they/`). Options B and C for they are dropped.
- **Layout: variant A** (three tiles side by side under "Your coach": face, first name, pronouns; name field below).
- **Names: a separate name per coach** (`Coaches.NamePerVariant` = true): John (he/him), Jane (she/her), Jules (they/them). Michał did not pick from the candidates; Jane and Jules are the coordinator's default and he may still change them.
- **Pronouns are fixed per coach**; no separate pronoun choice.
- A name the user typed stays when switching coach; an untyped default name follows the pick.
- Art follows the pick before Save; the tone tint still applies; works with the roast/tone setting.
- Tray icons follow the saved coach and are not tinted.
- Persona prompt carries the coach's name and pronouns and describes personality only. Coach lines stay organic AI text: never hardcode quotes in prompts or UI.
- The animated dashboard header must draw lashes / freckles from the rules and coordinates in `art/README.md`.
- Per-coach footer art: website/README only (the app has no footer).
