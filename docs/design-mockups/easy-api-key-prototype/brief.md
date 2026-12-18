# Brief: easy-api-key

**Request:** make the bring-your-own-key route painless for players whose Claude or Gemini plan can't be used by third-party apps: provider presets in Settings (OpenAI, Anthropic, Gemini via its OpenAI-compatible endpoint, Custom) that fill the endpoint and a default model, a link to the provider's key page next to the key field, and a note that Google AI Studio keys have a free tier.

- Type: feature
- Issue: #24 "Easier API key setup for Claude and Gemini" (follows the decision in #20: Anthropic and Google forbid plan sign-in in third-party apps, so API keys are the only route for them)
- Branch: `feature/easy-api-key`, worktree `couch-debrief.feature-easy-api-key`
- Base SHA: `b1b4baa` (origin/main)
- Chosen variant: **A, provider pills** (approved 2026-12-18, README `## Decision (2026-12-18)`). Reference screens: `screens-chosen/` (stages 01–12 at 600x720, 480x720, 600-full; there is no stage 06 in A). The prototype patch still contains B and C: implement only A and drop all B/C code (the ComboBox block, the key-first block, `ShowAdvanced`, `AdvancedLabel`, `ChangeLabel`, `ToggleAdvancedCommand`, `Detected`, `DetectedLine`, `ProviderSummary`, `UnknownKey`, `NoKeyYet`, `ShowPickerC`, `ShowEndpoint`, `NamedProviders`, `OnNewApiKeyChanged`'s auto-pick, `AiProvider.Blurb`).

## Provider facts (checked 2026-12-18)

| Preset | Endpoint (base URL) | Default model (proposed) | Key page | Notes |
|---|---|---|---|---|
| OpenAI | `https://api.openai.com/v1` | `gpt-6-luna` (cheapest current model, $0.10/$0.50 per MTok, reasoning effort down to `none`) | `https://platform.openai.com/api-keys` | All current models (`gpt-6.3-astra`, `gpt-6.2-sol`, `gpt-6.1-terra`, `gpt-6-luna`) are reasoning models. Bad key: **401** `invalid_api_key` (probed). |
| Anthropic | `https://api.anthropic.com/v1` (OpenAI SDK compatibility layer) | `claude-haiku-5-5` (fastest, from $0.10/$0.50 per MTok) | `https://platform.claude.com/keys/api-keys` (`/settings/keys` redirects there) | Bearer `authorization` header accepted. Anthropic calls the layer "primarily intended to test and compare model capabilities, and is not considered a long-term or production-ready solution". Bad key: **401** `authentication_error` (probed). |
| Gemini | `https://generativelanguage.googleapis.com/v1beta/openai` | `gemini-3.5-flash-lite` (stable, free tier, thinking defaults to `minimal`) | `https://aistudio.google.com/apikey` | Bearer key from AI Studio. Compatibility layer is "still in beta". Bad key: **400** `INVALID_ARGUMENT` "Please pass a valid API key", body is a JSON *array* (probed). |
| Custom | whatever is typed (today's default `https://openrouter.ai/api/v1`) | whatever is typed | none | OpenRouter, Ollama, LM Studio and others stay here. |

Free tier: Gemini 3.8 Flash, 3.6 Flash, 3.5 Flash-Lite and 3.1 Flash-Lite all have a free tier (input and output "Free of charge"); the free tier needs no billing account ("Active project or free trial"; some projects need verification). Free-tier prompts and responses **are used to improve Google's products**; paid-tier ones are not.

Sources:
- Anthropic OpenAI SDK compatibility: https://platform.claude.com/docs/en/api/openai-sdk
- Anthropic models: https://platform.claude.com/docs/en/about-claude/models/overview
- Gemini OpenAI compatibility: https://aistudio.google.com/docs/openai (ai.google.dev/gemini-api/docs/openai redirects here)
- Gemini models: https://aistudio.google.com/docs/models, https://aistudio.google.com/docs/models/gemini-3.8-flash
- Gemini thinking: https://aistudio.google.com/docs/thinking
- Gemini pricing / free tier: https://aistudio.google.com/docs/pricing; rate limits / billing: https://aistudio.google.com/docs/rate-limits; key page: https://aistudio.google.com/docs/api-key
- OpenAI models: https://developers.openai.com/api/docs/models
- Bad-key status codes: probed 2026-12-18 with a fake key (`curl -H "Authorization: Bearer invalid-test-key" <base>/chat/completions`).

## Does today's `CoachClient` work with each preset? Not as is.

`CoachClient.SendAsync` posts `{ model, max_tokens: 120, temperature: 0.8, messages: [system, user] }` with a Bearer key and reads `choices[0].message.content`. Endpoint, auth, system message and response shape work on all three. Three things do not:

1. **Anthropic rejects `temperature: 0.8`.** "On Claude 4.7 and later models … a `temperature` below 1 … returns a 400 error. Omit both fields." Every current Claude model is 4.7 or later, so every Anthropic take would fail ("Couldn't reach the AI"). Fix: omit `temperature` for Anthropic.
2. **Thinking eats the 120-token budget.** Claude 5 models think by default through the compatibility layer (adaptive; Haiku 5.5 default effort medium), and Gemini counts thought tokens inside the output limit ("including thought tokens"; 3.8/3.6 Flash default to medium thinking, thinking cannot be turned off on Gemini 3/4). OpenAI's current models are all reasoning models, and `max_completion_tokens` covers reasoning tokens. With 120 tokens the reply can come back empty or cut off → `TakeState.Failed`. Fix: raise the budget (e.g. 1024) and let the prompt keep the take short; ask for the least thinking each provider allows (OpenAI `reasoning_effort: "none"`; Gemini Flash-Lite already `minimal`, Gemini Flash `low` via `reasoning_effort`; Anthropic ignores `reasoning_effort` and returns 400 for `thinking: {type: "adaptive"}`).
3. **OpenAI: `max_tokens` is deprecated** and older reasoning models reject it (use `max_completion_tokens`); reasoning models may reject `temperature`. Not confirmed for `gpt-6-*` in the docs; needs a live check.
4. **Gemini bad key is a 400, not a 401/403**, so it shows as "Couldn't reach the AI" instead of the bad-key state. Fix: treat a 400 whose body mentions `API_KEY_INVALID` / "valid API key" as `TakeState.BadKey`.

**Decided: fix these in this issue** with a small per-preset request profile on `AiProvider`, chosen by `AiProvider.FromUrl(settings.AiBaseUrl)` inside `CoachClient.SendAsync`:

| Preset | Token field and budget | `temperature` | Thinking |
|---|---|---|---|
| OpenAI | `max_completion_tokens`, raised (e.g. 1024) | omitted | `reasoning_effort: "none"` |
| Anthropic | `max_tokens`, raised (e.g. 1024) | omitted | nothing sent (the layer ignores `reasoning_effort`; `thinking: adaptive` is a 400) |
| Gemini | `max_tokens`, raised (e.g. 1024) | 0.8 (kept) | `reasoning_effort: "low"` for Flash models (Flash-Lite's default is already minimal; 3.8 Flash rejects `minimal`) |
| Custom | `max_tokens: 120` | 0.8 | nothing: **today's exact request** |

Plus: a 400 whose body mentions `API_KEY_INVALID` or "valid API key" (Gemini returns a JSON array body) → `CoachTakeException(TakeState.BadKey)`. The take stays short through the prompt (`CoachPrompt.Clean` already trims). **Not verified against the live APIs** (no real keys available here); the PR must say so.

Key storage is unchanged: `ApiKeyProtector` and `Settings.AiKeyProtected` stay as they are. The preset is inferred from the saved endpoint, so `Settings.cs` needs no new field.

## Affected areas and files

| Area | File | Change |
|---|---|---|
| Presets | new `src/CouchDebrief.App/ViewModels/AiProvider.cs` | record per preset: name, base URL, default model, key page, link text, request profile (no blurb); `FromUrl` (named preset whose base URL matches, else Custom); `FromKey` (prefix hint: `sk-ant-` Anthropic, `sk-or-` OpenRouter→Custom, `AIza` Gemini, `sk-` OpenAI) |
| Settings VM | new `src/CouchDebrief.App/ViewModels/SettingsViewModel.Provider.cs`; `SettingsViewModel.cs` (two lines: `InitProvider(settings)` in the constructor, `if (BlockSave()) return;` at the top of `Save`) | `Provider`, `IsOpenAi/IsAnthropic/IsGemini/IsCustom`, `KeyLink`, `KeyWarning`, `OpenKeyPageCommand` (`OpenUrl` replaceable in tests), save guard. No B/C bits |
| Settings window | `src/CouchDebrief.App/Views/SettingsWindow.axaml` | the "AI coach" section (last section) rebuilt as variant A: four `segment` pills, then (once one is picked) Endpoint (Custom only), "API key" label row with the key-page `link` button on the right (named presets), key box + Forget key, Marigold `KeyWarning` or muted `KeyHint`, Model |
| AI client | `src/CouchDebrief.App/CoachClient.cs` | per-preset request profile (table above); Gemini 400 bad key → `BadKey`; Custom unchanged |
| Settings record | `src/CouchDebrief.Core/Settings.cs` | no new field; fresh-install default endpoint stays OpenRouter (doc comment on `AiBaseUrl` may name the presets) |
| Main window | `src/CouchDebrief.App/Views/MainWindow.axaml` (line ~362, the no-key card under "{CoachName} needs an AI key to talk") | **reword** "Stats work without one. Add any OpenAI-compatible endpoint, like OpenRouter, to get his take on each game." to point at the presets and Gemini's free tier, one sentence, e.g. "Stats work without one. Pick OpenAI, Anthropic or Gemini (free tier) in Settings to get his take on each game." Copy only; the "Add an AI key" link stays |
| Tests | `tests/CouchDebrief.Tests/CoachClientTests.cs`, `ScreenshotTests.cs` (settings AI section per preset; no-key card copy), new settings-provider tests | see acceptance criteria |
| Unchanged | `ApiKeyProtector.cs`, key storage, `CoachPrompt`, metrics | |

Prototype-only (drop when implementing): the `PROTO_VARIANT`/`PROTO_STATE` branch in `App.axaml.cs`, `Variant`/`IsA`/`IsB`/`IsC`/`VariantName`/`Next/PrevVariant`/`ProtoOn`, the floating switcher and the ←/→ handler in `SettingsWindow.axaml.cs`, the unchosen variants' XAML, `tests/CouchDebrief.Tests/PrototypeEasyApiKeyStages.cs`.

### Overlap with parallel branches (`git diff --stat origin/main...<branch>` plus uncommitted worktree changes, 2026-12-18)

- `feature/player-picker` (committed): `SettingsViewModel.cs` (constructor gets `Func<Settings>? current` and `InitPlayer`, `Save` builds on `_current`), `SettingsWindow.axaml` (+83 lines, a player section), `SettingsWindow.axaml.cs`, `Settings.cs` (new player fields next to `AiBaseUrl`), `MainViewModel.cs`, `ScreenshotTests.cs`. **Conflicts expected in `SettingsViewModel.cs` constructor/`Save` and `SettingsWindow.axaml(.cs)`**; small, since this feature lives in its own partial file and touches only the last ("AI coach") section. Merge whichever lands second on top.
- `feature/animate-john` (uncommitted): `App.axaml.cs`, `MainViewModel.cs`, `MainWindow.axaml(.cs)`, `ScreenshotTests.cs`, `CoachTakeTests.cs`. **Overlap in `MainWindow.axaml`** (the no-key line reword, one line) and possibly `ScreenshotTests.cs`.
- `feature/history-restarts` (#4; no source changes yet, plans App.axaml.cs, MainViewModel, MainWindow): possible one-line overlap in `MainWindow.axaml` (no-key line).
- `feature/whiff-tuning` (ReplayAnalyzer, FakeReplay, parity tests), `feature/landing-page` (`site/`): no overlap.

## Behaviour

1. Presets: OpenAI, Anthropic, Gemini, Custom. Picking a named preset sets the endpoint and the default model (overwriting a model typed for another provider). Picking Custom restores the custom endpoint/model the player had saved, else OpenRouter's endpoint and an empty model.
2. On open, the preset is inferred from the saved endpoint; a saved model is kept (not reset to the default). A fresh install (no key, no model) opens with nothing picked.
3. Each named preset has a link on the "API key" label row to its key page (opens in the browser): "Get an OpenAI key", "Get a Claude key", "Get a free AI Studio key". The free-tier note is that one line (no data-use sentence). Custom has no link.
4. Key/provider mismatch: a typed key whose prefix names another provider shows a Marigold line ("That looks like a Gemini key, not an Anthropic one."); Save still works (prefix is only a hint). A **saved** key from another provider (switched preset, nothing typed) shows "Your saved key is for OpenAI. Paste a Gemini key." and Save is blocked with "Paste a Gemini key, or switch back to OpenAI." Switching back clears it.
5. Endpoint validation unchanged ("The AI endpoint needs to be a full URL, like https://openrouter.ai/api/v1.").
6. A bad key is reported where it is today: the main window's bad-key state ("Check it in Settings"), now also for Gemini's 400.
7. Before a pick (fresh install) the section shows only the pills and "Pick where your key is from. Without one you still get the stats."; Save with nothing picked and no key keeps today's behaviour (stats only).
8. The main window's no-key line names the presets and Gemini's free tier.

## Acceptance criteria

- `new SettingsViewModel(new Settings())`: `Provider` is null; setting `IsAnthropic = true` gives `AiBaseUrl == "https://api.anthropic.com/v1"` and `AiModel == "claude-haiku-5-5"`; `IsGemini = true` gives the Gemini endpoint and `gemini-3.5-flash-lite`.
- Settings with `AiBaseUrl = "https://api.openai.com/v1"`, `AiModel = "gpt-6.1-terra"`: `Provider == OpenAi`, `AiModel` still `gpt-6.1-terra`.
- Settings with a custom endpoint: `Provider == Custom`; picking OpenAI then Custom restores the custom endpoint and model.
- Saved OpenAI key, `IsGemini = true`, no key typed: `KeyWarning` names OpenAI; `Save` does not raise `Saved` and sets `Error`; `IsOpenAi = true` clears the warning.
- `OpenKeyPageCommand` with Gemini picked calls `OpenUrl("https://aistudio.google.com/apikey")`.
- `CoachClient` against a fake handler: Anthropic preset request has no `temperature`; OpenAI uses `max_completion_tokens`, no `temperature`, `reasoning_effort: "none"`; budget per profile; Gemini 400 with `API_KEY_INVALID` (array body) → `CoachTakeException(BadKey)`; a Custom request is byte-for-byte today's (`max_tokens` 120, `temperature` 0.8).
- The main window no-key card no longer says "like OpenRouter" and names OpenAI, Anthropic, Gemini and the free tier.
- Settings window renders at 600×720, 480×720 and full height for each preset, nothing clipped (existing `Open` helper checks), the provider group has `AutomationProperties.Name`, the key link is keyboard-reachable.
- `ApiKeyProtector.cs` unchanged.

## Decisions (2026-12-18, README `## Decision`)

- Variant A. Default models `gpt-6-luna`, `claude-haiku-5-5`, `gemini-3.5-flash-lite`.
- `CoachClient` per-preset profile in this issue; not verified with live keys (say so in the PR).
- Free-tier note: one line, no data-use sentence.
- No OpenRouter preset (stays under Custom); fresh-install default endpoint unchanged.
- Anthropic through its OpenAI compatibility layer; native Messages API out of scope.
- Main window no-key line reworded to point at the presets and Gemini's free tier.
- No new `Settings` field; `ApiKeyProtector` unchanged.
- Key-prefix detection is a hint only (typed-key mismatch warning) and never blocks Save; only a saved key from another provider blocks Save.
