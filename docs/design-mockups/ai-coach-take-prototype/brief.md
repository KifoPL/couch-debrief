# Brief: ai-coach-take

**Request:** after each saved game, send that game's metrics to the configured OpenAI-compatible endpoint with a John Debrief persona prompt and show his 1–2 line take under the game's stats; handle no key, bad key, timeouts and rate limits.

- Type: feature
- Issue: #1 "AI coach take per game" (related, out of scope: #2 roast intensity, which will feed the same prompt)
- Branch: `feature/ai-coach-take`
- Base SHA: `1f150eb2ef136536db54b53726d9958475e62c1f3f7470f0f5d70d9ac5dbc9ee` (origin/main)
- Chosen variant: **C, "John says it"** (approved 2026-12-18, no tweaks; see README `## Decision (2026-12-18)`). Reference screens: `screens-chosen/`. The prototype patch contains all three variants; implement only C (drop `Variant`, `IsA/IsB`, the B card, the A list block, the switcher, `ProtoMode`/`Fail` and `Prototype/`).

## Affected areas and files

| Area | File | Change |
|---|---|---|
| Main window view | `src/CouchDebrief.App/Views/MainWindow.axaml` | Variant C: the hero bubble shows the newest game's take (`HeroLine`), John's art follows it (`HeroArt`), the note under the bubble names the game or shows the pending/error line with its link and pending bar (`HeroNote`, `HeroPending`, `HeroHasAction`). Session cards keep each take as a quiet quoted muted line under the stats. Motion styles for the take. |
| Main window code-behind | `src/CouchDebrief.App/Views/MainWindow.axaml.cs` | only for the prototype switcher (←/→) and a `Motion` flag for headless shots; nothing for production except possibly the motion class |
| Main view model | `src/CouchDebrief.App/ViewModels/MainViewModel.cs` | `ReplayEntry` gains `Game`, `TakeState`, `Take`, `TakeNote`, `TakeAction`, `DoTakeActionCommand`; `MainViewModel` gains `AskCoach`, `AskTake`, `SetTake`, `Latest`, `HeroLine`, `HeroArt`, `HeroNote`, `HeroPending`, `HeroHasAction`; `Fill` calls `AskTake` after analysis (replaces the `TODO(next)` comment) |
| App wiring | `src/CouchDebrief.App/App.axaml.cs` | wire `AskCoach` to the real client using `Settings.AiBaseUrl`, `AiModel`, `ApiKeyProtector.Unprotect(AiKeyProtected)` |
| New: coach client | new, e.g. `src/CouchDebrief.App/CoachClient.cs` (HTTP) | POST `{AiBaseUrl}/chat/completions`, maps HTTP results to take states (below) |
| New: prompt | new, e.g. `src/CouchDebrief.RocketLeague/CoachPrompt.cs` (pure, testable) | builds system + user messages from one `RocketLeagueMetrics` |
| Settings | `src/CouchDebrief.Core/Settings.cs` | read only (AiBaseUrl, AiModel, AiKeyProtected, CoachFirst). No new field in this issue; #2 adds the tone |
| Key storage | `src/CouchDebrief.App/ApiKeyProtector.cs` | read only (`Unprotect`) |
| Settings window | `src/CouchDebrief.App/Views/SettingsWindow.axaml`, `SettingsViewModel.cs` | unchanged; "Check it in Settings" / "Add an AI key" open it |
| Game notes | `src/CouchDebrief.RocketLeague/GameNotes.cs` | unchanged (stats line above the take) |
| Tests | `tests/CouchDebrief.Tests/` | new prompt tests, client error-mapping tests (fake `HttpMessageHandler`), view model state tests, screenshot test for the chosen variant |

## Behaviour

1. After a saved replay is analysed (`MainViewModel.Fill` succeeds), the app asks for the take for that game only. Backfilled games never call the AI.
2. Take states on `ReplayEntry.TakeState`: `None`, `NoKey`, `Pending`, `Ready`, `BadKey`, `Timeout`, `RateLimited`.
3. No key (`MainViewModel.NeedsKey`): no request; the hero keeps John's local line and the note under it shows "Add an AI key and John has a take on every game." with an "Add an AI key" link that opens Settings. Older games show nothing.
4. Pending: "John is watching the replay…" plus a small indeterminate bar (bar shows after 180 ms, per motion.md).
5. Ready (variant C): the take replaces John's line in the hero bubble for 45 minutes after the game was saved, then `CoachLine.For` takes over again; the note under the bubble reads "On your 20:24 loss, 1–3." The take text (1–2 sentences, capped at about 220 characters; trim the model's output, strip quotes). John's face (hero art) is proud after a win, unimpressed after a loss; the AI does not pick it. The session card keeps the take as a quiet quoted line.
6. Bad key (HTTP 401 or 403): "The AI endpoint turned your key down." + "Check it in Settings" (opens Settings).
7. Timeout (no response in 20 s, `MainViewModel.TakeTimeout`): "No answer from the AI in 20 seconds." + "Try again" (re-asks).
8. Rate limited (HTTP 429): "The AI says too many requests. Trying again in N s." counting down from `Retry-After` (default 20 s), then retries once by itself; "Try now" retries at once.
9. Any other failure (network error, 5xx, 404 model not found, unparsable body): timeout-style state worded "Couldn't reach the AI." + "Try again". No separate model-name message (decided; not screenshotted).
10. Coach first name from `Settings.CoachFirst` everywhere ("John" by default).
11. Takes live on the session entries (memory only); they are not persisted (history across restarts is issue #4).
12. Pending, bad key, timeout and rate limited show in the note under John's bubble (the bubble keeps his local line); "Check it in Settings" opens Settings, "Try again"/"Try now" re-ask.

## Prompt shape (extensible for #2)

`CoachPrompt.Build(RocketLeagueMetrics game, string coachFirst, CoachTone tone = CoachTone.Honest)` returns `(string System, string User)`:

- System: persona block ("You are {first} Debrief, a gamepad thumbstick on a couch who coaches Rocket League players. Dry and teasing, never mean, no swearing.") + rules block ("Reply with one or two sentences, under 220 characters. Quote at least one number from the stats. End with exactly one concrete thing to do next game. No greetings, no emojis.") + a tone block chosen by `tone` (only `Honest` exists now; #2 adds `Gentle`/`Savage` as new cases, no other change).
- User: compact JSON of the coached player's metrics for this game (result, score, length, goals, shots, shot_attempts, missed_shots, saves, double_commits, dc_strict, dc_behind, dc_def, pct_last_man, pct_zero_boost, whiffs) plus whether the teammate left early (`Dashboard.MateLeft`).
- Request: `model = Settings.AiModel`, `max_tokens` ~ 120, `temperature` ~ 0.8, `Authorization: Bearer <key>`.

## Acceptance criteria (each testable)

- A1: With a key and a fake endpoint returning 200, after `OnReplaySaved` the entry goes `Pending` then `Ready` and `Take` equals the trimmed reply.
- A2: With no key, `AskTake` makes no HTTP call and sets `NoKey` on the newest entry only.
- A3: 401 and 403 give `BadKey`; its action opens Settings (`OpenSettings` invoked).
- A4: A handler that never answers gives `Timeout` after `TakeTimeout`; "Try again" sends a second request.
- A5: 429 with `Retry-After: 8` gives `RateLimited` with "8 s" in `TakeNote`, counts down, then sends exactly one retry.
- A6: `CoachPrompt.Build` contains the coach's first name, the game's double commits and result, and a tone block; changing the tone changes only the tone block.
- A7: Variant C: with a `Ready` take on the newest entry saved under 45 min ago, `HeroLine` equals the take and `HeroArt` is proud/unimpressed by result; after 45 min `HeroLine` equals `Coach`.
- A8: Variant C renders at 960×680, 720×680 and full height with no clipping, in every state above (headless screenshot test).
- A9: Existing tests stay green.

## Decisions (2026-12-18, all approved)

- Variant C: the newest take speaks from John's bubble; session cards keep takes as quiet lines under the stats.
- Only replays saved while the app runs get a take; backfill and history stay AI-free (cost).
- The model returns plain text; John's face comes from the result (W/L), not from the model.
- With no key, the note under the bubble carries the "Add an AI key" link, and the existing "John Debrief needs an AI key to talk" card stays.
- The take holds the bubble for 45 minutes, then the local line returns.
