# Prototype: easy-api-key (issue #24)

Make the API-key route painless: pick OpenAI, Anthropic, Gemini or Custom in Settings and the endpoint and model fill in, with a link to that provider's key page and a note that AI Studio (Gemini) keys have a free tier.

Facts, sources, the `CoachClient` compatibility problems and affected files: [brief.md](brief.md).

## Run it live

```powershell
# from the repo root, on a checkout of b1b4baa
git apply docs/design-mockups/easy-api-key-prototype/prototype.patch
$env:PROTO_VARIANT = "A"          # A, B or C; the switcher (top right) and ←/→ change it live
$env:PROTO_STATE = "fresh"        # fresh (default), openai (an OpenAI key saved), custom (OpenRouter, key saved)
dotnet run --project src/CouchDebrief.App
```

With `PROTO_VARIANT` set the app opens only the Settings window, on made-up settings in memory: nothing is read from or written to `%APPDATA%\CouchDebrief`, no replays are read, no AI is called. Save and Cancel close it. The key-page links open the real pages in your browser. **Without `PROTO_VARIANT` the normal app starts on your real settings and replays.** Revert with `git apply -R docs/design-mockups/easy-api-key-prototype/prototype.patch`.

Re-capture: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeEasyApiKeyStages"` (writes `screens/<variant>/key-<nn>-<stage>-<size>.png`; sizes `600x720` and `480x720` are scrolled to the AI section, `600-full` is the whole window).

## Variants

- **A, provider pills.** "AI coach" opens on four pills (OpenAI · Anthropic · Gemini · Custom). Picking one shows the key field with the key-page link on its label row ("Get a free AI Studio key" for Gemini) and the model, filled in. Endpoint only appears for Custom. Everything visible, nothing folded.
  Stages (`screens/A/`): 01 fresh, 02 OpenAI, 03 Anthropic, 04 Gemini, 05 Gemini key typed, 07 Custom, 08 wrong key (Gemini key under Anthropic), 09 saved OpenAI key, 10 saved key + switched to Gemini, 11 … + Save (blocked), 12 bad endpoint + Save.
- **B, one dropdown.** A provider ComboBox whose items say what each is ("Free tier with an AI Studio key" under Gemini, also in the closed box). Then the key field with a "Get a key" button beside it. Model and endpoint fold behind "Change model or endpoint" for named providers; always open for Custom. Fewest controls on screen.
  Stages (`screens/B/`): as A, plus 06 model and endpoint unfolded.
- **C, key first.** One field: "Paste an OpenAI, Anthropic or Gemini key", with "No key yet? OpenAI · Anthropic · Gemini, free tier" links under it. Pasting picks the provider from the key's prefix and shows one line ("Gemini · gemini-3.5-flash-lite", "Change"). Unknown keys ask "Whose key is this?" with the pills. OpenRouter keys go to Custom with OpenRouter's endpoint.
  Stages (`screens/C/`): 01 fresh, 02 Gemini key pasted, 03 Anthropic, 04 OpenAI, 05 OpenRouter, 06 Change opened, 07 unknown key, 08 wrong key (switched to Anthropic after a Gemini key), 09 saved OpenAI key, 10 saved key + switched to Gemini + Save (blocked), 11 bad endpoint + Save.

Edge cases, all variants: switching provider overwrites the model with the new default; Custom brings back the saved custom endpoint and model; a typed key that looks like another provider's gets a Marigold line but can be saved; a saved key from another provider blocks Save ("Paste a Gemini key, or switch back to OpenAI."); a bad endpoint keeps today's error. A key the provider rejects still shows up where it does today, in the main window's bad-key state; the implementation also maps Gemini's 400 bad-key reply to it (brief.md).

## Motion (planned for the build; the prototype switches without animation)

- Pills and the dropdown switch at once (no animation), as the period pills and tone rows do.
- B/C: the folded model/endpoint block and C's detected line fade in and rise 8 px over 200 ms (`CubicEaseOut`) when they appear; nothing animates on the way out.
- The Marigold warning and the footer error fade in over 240 ms; no shake.

## Decision (2026-12-18)

Michał accepted **variant A, provider pills** ("A accepted", 10:31 UTC), after the recommendation of A. No tweaks. He was shown these defaults and did not change them:

- Default models: the cheapest per provider: `gpt-6-luna`, `claude-haiku-5-5`, `gemini-3.5-flash-lite`.
- `CoachClient` gets a small per-preset request profile in this issue, fixing: Anthropic rejecting `temperature` < 1, the 120-token budget being too small for thinking models (raise it and use each provider's lowest thinking setting), OpenAI `max_completion_tokens`/temperature for reasoning models, and Gemini's 400 bad-key reply mapped to `BadKey`. Custom keeps today's exact request. Live tests with real keys per provider are not possible here; say so in the PR as not verified.
- The free-tier note stays one line (no data-use sentence).
- OpenRouter stays under Custom; a fresh install's default endpoint is unchanged.
- Anthropic uses its OpenAI compatibility layer for now; the native Messages API is out of scope.
- The main window's no-key line: reword it to point at the presets and Gemini's free tier (small, in this issue).
- `Settings.cs` gets no new field (the preset is derived from the saved endpoint); `ApiKeyProtector` is unchanged.

## Open questions (answered in Decision above)

1. Which variant: A (pills, everything visible), B (dropdown, folded), C (key first, auto-detect)?
2. Default models: `gpt-6-luna`, `claude-haiku-5-5`, `gemini-3.5-flash-lite` (cheapest/fastest; a take is two sentences). Or a stronger default such as `claude-sonnet-5-5` / `gemini-3.8-flash` (both have more thinking to budget for)?
3. `CoachClient` needs per-provider request changes to work at all with Anthropic (`temperature` 0.8 → 400) and reliably with thinking models (120-token budget). OK to include that in this issue? It needs one live test per provider with your keys before merge; can you provide them (or run the check yourself)?
4. Should the free-tier note also say that Google uses free-tier prompts to improve its products (they do; paid tier doesn't)? Assumed no, to keep it one line.
5. Add OpenRouter as a fifth preset (it is today's default endpoint) or keep it under Custom (assumed)? And should a fresh install's default endpoint change from OpenRouter?
6. Anthropic says its OpenAI compatibility layer is "not considered a long-term or production-ready solution". Fine for now, or plan the native Messages API for the Anthropic preset (#20 mentions it)?
7. The main window's no-key empty state says "Add any OpenAI-compatible endpoint, like OpenRouter". Reword it to name the presets / Gemini's free tier in this issue?

## Live check (2026-12-18)

Anthropic was verified with a real key: `LiveProviderTests.Anthropic_answers` got a take from `claude-haiku-5-5`, and a wrong key came back as a bad key. OpenAI and Gemini were not verified live because no key was available; their request profiles follow the providers' docs (brief.md). Re-run with `COUCH_LIVE_<PROVIDER>_KEY` set: `dotnet test --filter FullyQualifiedName~LiveProviderTests`.

