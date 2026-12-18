# Prototype: ai-coach-take (issue #1)

After each saved game, John reads that game's numbers through your AI endpoint and gives a 1–2 line take under the game's stats, with clear states for no key, a rejected key, a timeout and rate limiting.

## Run it live

```powershell
# from the repo root, on a checkout of 1f150eb
git apply docs/design-mockups/ai-coach-take-prototype/prototype.patch
$env:PROTO_VARIANT = "A"            # A, B or C
$env:PROTO_FAIL = "none"            # none, nokey, badkey, timeout, ratelimited (optional)
dotnet run --project src/CouchDebrief.App
```

Fixture data only (no real replays, settings or AI calls). A floating switcher at the bottom right: ←/→ (or the arrow keys) switch variants, "Save a replay" adds a game and asks the fake AI, and "AI: …" chooses what the fake AI does next. Revert with `git apply -R docs/design-mockups/ai-coach-take-prototype/prototype.patch`.

Re-capture the screenshots: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeAiCoachTakeStages"`.

## Variants

- **A. In the list:** each game in "This session" gets John's take under its stats line, with a small John on the couch. Errors and the key link sit in the same slot. Below the fold at 960×680.
- **B. Last game card:** a new "Last game" card under the Next game strip: result, stats line, then John's take, larger. The session list keeps older takes as quiet quoted lines. Above the fold, but it pushes "Your numbers" down.
- **C. John says it:** the take replaces John's speech bubble for the newest game and his face follows the result. The note under the bubble says which game ("On your 20:24 loss, 1–3"), or shows the pending/error line and its link. The session list keeps takes as quiet lines.

Stages per variant (`screens/<variant>/take-<stage>-<size>.png`, sizes `960x680`, `720x680`, `960-full`, `720-full`):
01 no key, 02 pending, 03 success, 04 bad key, 05 timeout, 06 rate limited.

## Motion (not visible in headless shots)

- Pending: a small coral indeterminate bar under "John is watching the replay…" (the only loop). Headless shots catch it at frame 0, so the bar is not visible in them.
- Success: the take fades in and rises 8 px over 200 ms (cubic ease-out). In C, John's face snaps to proud/unimpressed with the new line.
- Error: the error line fades in over 240 ms, no shake.
- Rate limited: the seconds count down once a second; at 0 it retries by itself.

## Open questions

1. Which variant: A (every game keeps its take, below the fold), B (newest game gets its own card at the top) or C (John's bubble speaks about the last game)?
2. Should backfilled older games ever get a take (costs one request each), or only games saved while the app runs (assumed)?
3. Should takes be saved with the game history so they survive a restart (assumed no for this issue)?
4. With no key, the per-game "Add an AI key" link and the existing "needs an AI key" card both show. Keep both, or drop one?
5. Should the model also choose John's mood (JSON reply), or is win = proud, loss = unimpressed enough (assumed)?
6. In C: how long should the take hold the bubble before the local line returns (for example 45 minutes, like other "recent" lines)?
7. Other failures (no network, 5xx, wrong model name) are assumed to look like the timeout state with "Couldn't reach the AI." Is a separate "check the model name" message wanted?

## Decision (2026-12-18)

Approved by Michał: **Variant C, "John says it"**, with no tweaks to the prototype.

Open questions, all answered with the proposed defaults (Michał approved them as listed):

1. Only games saved while the app runs get a take. Games found at startup get none (no AI request per old game).
2. Takes are not persisted; they are gone after a restart (history across restarts is issue #4).
3. With no key, only the newest game shows the "add a key" link to Settings. The existing "John Debrief needs an AI key to talk" card stays.
4. John's face follows the result: win = proud, loss = unimpressed. The AI does not pick the face.
5. The take stays in John's bubble for 45 minutes, then his usual line comes back.
6. No network, server errors (5xx) and a wrong model name all show the timeout-style state, worded "Couldn't reach the AI." with "Try again". No separate "check the model name" message.

Kept from the brief: bad key (401/403), 20 s timeout, and rate limited (429, countdown from the server's retry-after, 20 s when absent, auto-retry plus "Try now"). Keep the prompt's tone slot so issue #2 (roast intensity) can plug in.

Base SHA: 1f150eb (origin/main unchanged at approval).

### Fixed along the way

- Obsolete `Watermark` on the Settings text boxes (AVLN5001 warning) renamed to `PlaceholderText`.
- Prototype bug: "Try now" during a 429 countdown could start a second retry loop. Covered by `Try_now_stops_the_countdown`.
- README screenshots `settings.png` and `main-replays.png` depended on the machine's replay folder and the clock. Screenshot tests now use a fixed folder and clock.
