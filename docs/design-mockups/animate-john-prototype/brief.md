# Brief: animate-john (issue #12)

**Request:** morph John between his expressions (and the new activity states watching, taking notes, roasting) in the dashboard header and the tray icon.

- Type: feature. Issue: #12 ("morph between the 7 expressions (watching, taking notes, roasting) in header/tray.").
- Branch: `feature/animate-john`. Base SHA: `26fe4d7dee9d2a28f75d60567e0ca6904d2849e325c3086229d050bf71b066e7` (see README `## Decision`, which overrides this brief).
- Art: the artist's set in `docs/design-mockups/animate-john-prototype/art/` (README there): `poses.json` (9 poses: smug, unimpressed, watching, blink, proud, asleep, shocked, notes, roast), notepad and pen props, 16/32 px tray icons per pose.

## John's states (new `JohnState` on `MainViewModel`)

| state | when | face (hero and tray) |
|---|---|---|
| Idle | game not running | `CoachMood` as today (asleep, smug, …) |
| Watching | game running | `CoachMood` as today (watching for a fresh session or few games) |
| Notes | a replay was saved: from reading it until the AI take is in (`ReplayEntry.Reading` or `TakeState.Pending`) | `notes` (notepad + pen) |
| Roasting | the take holds the bubble (`HeroTakes`, 45 min) | `roast` after a loss (was unimpressed), `proud` after a win |

Errors (bad key, timeout, rate limit) leave Notes: John goes back to his mood face; the note and its action carry the error.

## Affected files and areas

- `src/CouchDebrief.App/ViewModels/MainViewModel.cs`: `JohnState`, `ReplayEntry.Reading`, `HeroArt` (notes/roast keys), `CanBlink` (not while taking notes), `NotifyHero`, `Fill` (Reading cleared after the take is asked), prototype switcher commands.
- `src/CouchDebrief.App/Views/MainWindow.axaml` (+ `.axaml.cs`): hero John is two bitmap layers drawn from code (was a bound `svg:Svg` + `JohnBlink`); the frame player, the blink (now John's own face with the eyes shut), the reading loop.
- `src/CouchDebrief.App/App.axaml.cs` + `App.axaml` tray: icon and tooltip follow `JohnState` (`TrayJohn`).
- `src/CouchDebrief.App/JohnTint.cs`: `Apply(markup, tone)`.
- New: `src/CouchDebrief.App/Prototype/ProtoAnimateJohn.cs` (pose builder from poses.json, SVG morph, variant timelines, tray .ico builder; becomes production code under a real name), `src/CouchDebrief.App/Assets/john/anim/` (poses.json, prop-notepad.svg, prop-pen.svg, tray/*.svg).
- Tests: `CoachTakeTests` (loss face is `couch-roast.svg`), `ScreenshotTests` (no `JohnArt` control any more), new `PrototypeAnimateJohnStages`.
- Docs to update on implementation: `DESIGN.md` / `.impeccable/design-full.md` Motion ("mood changes snap for now"), `docs/john-expressions.md` (notes, roast, props).

## Acceptance criteria

1. `MainViewModel.JohnState` is Idle/Watching/Notes/Roasting per the table above (unit test per transition, including error states leaving Notes).
2. Saving a replay switches the hero art to `notes` at once (before analysis finishes) and to `roast`/`proud` when the take is Ready.
3. Each change in the header plays the chosen variant's transition within 440 ms and ends on exactly the target pose (frame at t=1 equals the static pose markup).
4. Only one loop exists: the notes reading loop, only while Notes and the window is visible (variants B, C).
5. The tray icon shows the artist's hand-pixelled 16/32 icon for the current pose (one .ico with both sizes), the tooltip shows the hero note; tray art is never tinted.
6. Every pose is tinted by the coach tone on every layer (lids, brows); props keep their colours except the pen eraser (shade colour).
7. With Windows animations off (or `MainWindow.Motion = false`), changes snap and nothing loops.
8. 960×680 and 720 wide: hero unchanged in size (168×126).

## Assumptions

- Roasting after a loss uses the new `roast` face instead of `unimpressed`; wins stay `proud`.
- The tray changes on state changes only, never loops (the game is fullscreen; invisible until useful).
- "Taking notes" starts the moment the replay lands, not only once the AI is asked.
