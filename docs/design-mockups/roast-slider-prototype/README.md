# Prototype: roast-slider (issue #2)

Pick how hard John goes on you, from gentle biggest fan to savage rival; it changes how his take is worded, never the numbers.

## Run it live

```powershell
# from the repo root, on a checkout of ac7f716
git apply docs/design-mockups/roast-slider-prototype/prototype.patch
$env:PROTO_VARIANT = "B"
$env:PROTO_FAIL = "none"            # none, nokey, timeout (optional)
dotnet run --project src/CouchDebrief.App
```

Fixture data only (no real replays, settings or AI calls; Settings → Save stays in memory). Open Settings (top right), pick a row, Save, then "Save a replay" in the floating switcher at the bottom right: the fake AI answers in the picked tone. "AI: …" makes it time out instead. Revert with `git apply -R docs/design-mockups/roast-slider-prototype/prototype.patch`.

Re-capture: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeRoastSliderStages"`.

## Round 2 (2026-12-18): variant B, organic lines, new John

- **B, personality rows in Settings.** Under the coach's name: three rows, each with John's portrait, the tone's name and one line on what that tone is like. A filled coral dot and coral border mark the pick; Save keeps it; the next game's take uses it. A (slider) and C (dashboard pills) are dropped.
- **No canned lines.** The prompt describes each tone by attitude only and tells the model to use its own words, no catchphrases or stock lines. The issue's phrases were examples of the range and appear nowhere. The rows show a description of the attitude, not a line John "says": a fixed quote would promise wording the AI never uses, and a live preview would cost three AI requests every time Settings opens (see open question 2).
- **New John for the rows:** off the couch, head/bust portraits drawn for this round (in `art/`, see `art/README.md`): Gentle adoring (🥰: hearts, blush), Honest scrutinising (🧐: monocle), Savage furious (🤬: censored-symbol mouth).
- The fake AI's sample takes (screens 04–06) are rewritten as ordinary lines too.

Stages (`screens/B/tone-<nn>-<stage>-<size>.png`): 01 Settings as opened (Honest), 02 Gentle picked, 03 Savage picked (Settings window at `600x720`, `480x720`, `600-full`); 04 next game pending, 05 savage take, 06 gentle take (main window at `960x680`, `720x680`, `960-full`, `720-full`).

## Round 3 (2026-12-18): engineer John, Gentle contrast, tone tint

- **Settings header:** John the engineer (hard hat, wrench), `art/john-settings-engineer.svg`, in place of the plain John: this is the tinkering screen.
- **Gentle portrait:** lighter shell, redder hearts (artist's update).
- **John follows the tone everywhere.** `JohnTint` reads John's SVG and swaps the two shell colours before rendering (Gentle `#FF8468`/`#E25C48`, Honest unchanged `#FF5B3A`/`#D43D22`, Savage `#EE3D2A`/`#BC2618`, from `art/README.md` "Tone tints"). It is a MultiBinding on the art path and the tone, so it updates live: the dashboard John (every mood, and the blink) changes when the tone is saved; the Settings header previews the tone while you pick it. The three tone portraits in the rows keep their own drawn colours. The tray and window icons are not tinted (question 7).

Stages: 01–03 Settings in each tone (header John tinted), 04 next game pending (savage), 05 savage take, 06 gentle take, 07 honest take: the dashboard John in each tone.

## Motion (not visible in headless shots)

- The picked row's border and dot switch to coral at once; focus is the 2 px Paper ring. No other animation.
- After Save, the next take behaves as in #1 (pending bar after 180 ms, take fades in and rises 8 px over 200 ms).

## Open questions

1. Three stops (assumed), or a finer scale such as five?
2. Row text: keep the attitude descriptions (assumed), or, when a key exists, offer a "Hear him" button that asks the AI for one line on your last game in that tone (one request per press)?
3. Savage keeps "no swearing" (assumed, brand voice), shown as censored symbols in the art. A swearing opt-in later?
4. Should saving a new tone also redo the take currently in John's bubble (one extra request), or only apply from the next game (assumed)?
5. Should John's local lines (no key, between games) follow the tone too, or only the AI take (assumed)?
7. Should the tint also reach the tray and window icons (hand-pixelled 16/32 px, assumed no)?
6. Should the new tone portraits also show elsewhere (for example as John's face in the dashboard bubble while a take in that tone is up)? Assumed no: the dashboard keeps the couch art and the result-based face.

## Decision (2026-12-18)

Approved by the user: "perfect, approved" on round 3.

- **Variant B** as in round 3: three personality rows (Gentle / Honest / Savage) in Settings under the coach's name, each with the artist's tone portrait (`art/john-tone-{gentle,honest,savage}.svg`), the tone name and a one-line attitude description. Coral border plus filled dot mark the pick. Honest is the default and keeps today's behaviour. A and C are dropped: remove all their prototype code.
- **No hardcoded or canned lines anywhere** (user: "I want organic messages … I don't want hardcoded quotes"). The prompt describes each tone by attitude only and tells the model to use its own words (no catchphrases, memes or stock lines). The issue's example phrases must not appear in code, prompts, UI or tests. The no-swearing / no remarks on looks, family or life outside the game rule holds in every tone. The tone changes the wording only, never the numbers sent to the AI.
- **John redrawn for the rows** (user asked for 🥰 🧐 🤬, off the couch): use the artist's SVGs as-is, including the updated higher-contrast Gentle (lighter shell, redder hearts).
- **Settings header John is the engineer** (hard hat + wrench, `art/john-settings-engineer.svg`), because Settings is the tinkering screen.
- **The tone tints John everywhere in the app** (user: "change slightly the hue and brightness of the John himself in the app and in all screens"): swap shell `#FF5B3A` and shade `#D43D22` on every element. Gentle `#FF8468`/`#E25C48`, Honest unchanged, Savage `#EE3D2A`/`#BC2618`. Applies to the dashboard John in every mood and blink, the Settings header engineer John, and any other John art in app windows. It updates live on Save; the Settings header previews the tone being picked before Save. The tone portraits keep their own drawn colours. Tray and window icons are not tinted.
- Open questions settled by the user's approval of round 3 as shown: three tones; attitude descriptions (no "Hear him" button); Savage never swears; a new tone applies from the next game (no redo of the current take); only the AI take follows the tone (local lines unchanged); portraits only in Settings; Settings header previews before Save.
- Add the new expressions (tone portraits, engineer, tone tints) to `docs/john-expressions.md`.
- The `.agents/skills/ship-feature/` edits in the worktree (impeccable for UI, Fable `artist` agent for drawing, `references/artist-agent.md`) are the user's request and ship in this PR.
- Base SHA unchanged: ac7f716b8e21028653ef5195274a8dd5558ec44e71df592aabed5aea220c4855 (checked after approval).

### Fixed along the way

- An unrecognised or missing `CoachTone` in settings.json loads as Honest and keeps every other setting (before: the parse failure reset the whole file, losing the API key).
- `.impeccable/design-full.md` "no clip paths" rule narrowed to allow the rounded tile clip of the tone portraits.
