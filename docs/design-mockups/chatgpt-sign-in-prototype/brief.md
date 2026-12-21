# Brief: chatgpt-sign-in (issue #23, background #20)

**Request:** let players sign in with ChatGPT so their Plus or Pro plan pays for the coach, next to "GitHub Copilot" and the API keys.

- Type: feature.
- Branch: `feature/chatgpt-sign-in`.
- Base SHA: `73fa6c85536209e014d281508c3c6edd44a70a33cf7248d93fdae51cbc66f0c2` (origin/develop).
- OpenAI facts (flow, scopes, endpoints, error codes, branding): [research.md](research.md). #23's "blocked on a client id" is outdated. Open-source apps register dynamically (`client_id=dynamic_agent_client` on first sign-in, then the issued `oaiapp_…` id).
- Chosen variant: **B, plans first** (approved 2026-12-21; see README `## Decision`). The provider pills sit in two labelled rows, "Your plan" (ChatGPT, GitHub Copilot) and "API key" (OpenAI, Anthropic, Gemini, Custom). ChatGPT **and GitHub Copilot** show their states as plain lines with links, not cushion cards.
- Screens: [screens-chosen/](screens-chosen/). They hold `chatgpt-<nn>-â€¦`, `copilot-<nn>-â€¦` (Copilot as plain lines) and `main-<nn>-â€¦`. The A and C code is still in the patch for a live look only. Build only B: the `Proto` switcher, the A/C pill rows, the ChatGPT card and Copilot's card are dropped.

## Affected files and areas

Prototype changes are in `prototype.patch`. A real build touches these:

- `src/CouchDebrief.Core/Settings.cs`: new `UseChatGpt`, `ChatGptTokenProtected` (issued client id + tokens as JSON, DPAPI like `AiKeyProtected`), `ChatGptEmail`, `ChatGptPlanUsage`. A real build may also need a per-install `ext_agent_host_id` (`urn:uuid:…`).
- `src/CouchDebrief.App/ViewModels/AiProvider.cs`: `AiProvider.ChatGpt`, `IsChatGpt`, `IsPlan` (Copilot or ChatGPT: no key fields).
- `src/CouchDebrief.App/ViewModels/SettingsViewModel.ChatGpt.cs` (new): `ChatGptState`, `ChatGptAccount`, `ChatGptSignInException`, sign-in, cancel, enable plan usage (`prompt=consent`), sign out/undo, "Manage usage", "Use an API key", save rules.
- `SettingsViewModel.cs` (init + Save), `SettingsViewModel.Provider.cs` (`IsPlan` in place of `IsCopilot` for key fields, `KeyWarning`, `BlockSave`), `SettingsViewModel.Copilot.cs` (`ShowKeyFields`).
- `src/CouchDebrief.App/Views/SettingsWindow.axaml` (+ `.axaml.cs`): the AI coach section. Two labelled pill rows, ChatGPT as lines, and the **GitHub Copilot panel rewritten as lines**. The device code keeps its large Fredoka `code` style, with "Copy code" and "Open GitHub" as links. The Copilot sign-in behaviour is unchanged. The `reveal`/`fade` wrappers of the old cards go away, along with their motion (see README Motion).
- `src/CouchDebrief.App/ViewModels/MainViewModel.cs`:
  - `NeedsKey` (ChatGPT needs tokens and plan usage).
  - `BadKeyNote`, `UsedUpNote`.
  - `Action(UsedUp)` = "Manage usage": `RunHeroAction` opens https://chatgpt.com/settings/usage.
  - Second action `HeroKeyAction` "Use an API key", which runs `OpenSettingsOnKey`.
  - Plan usage off: the NoKey note "Turn on plan usage in Settings and {coach} has a take on every game." (summary: "â€¦sums up every session."), action "Turn on plan usage".
  - New `OpenUrl`.
- `src/CouchDebrief.App/Views/MainWindow.axaml`: the hero's action is now a WrapPanel of up to two links.
- `src/CouchDebrief.App/App.axaml.cs`: `OpenSettingsOnKey` opens Settings with OpenAI picked (`GptUseKey`).
- `docs/design-mockups/copilot-signin-prototype/screens-chosen/` and `CopilotSigninScreenshotTests` show the old Copilot card. They change with this feature.
- Not prototyped (new for the build):
  - A `ChatGptSignIn` service: loopback listener on `127.0.0.1:<port>/auth/callback` started before the browser opens, PKCE S256, state/nonce, token exchange, ID-token validation, refresh, saving the issued client id per account.
  - A `ChatGptCoach` that calls `POST /v1/responses` with `stream: true` and `store: false`, succeeds only on `response.completed`, and maps the `subscription_sharing_*` errors to `TakeState`.
  - Model choice from `GET /v1/models` (`visibility == "list"`).
  - Wiring in `App.axaml.cs`.
- Tests that assert today's pills (`CopilotSigninScreenshotTests.Check` expects `GroupName="provider"` with "GitHub Copilot" first, `ScreenshotTests.Settings_provider_pills_render`, `SettingsProviderTests`) must follow the chosen pill layout.

## Acceptance criteria

1. Settings shows the pills in two labelled rows, "Your plan" (ChatGPT, GitHub Copilot) and "API key" (OpenAI, Anthropic, Gemini, Custom), as one radio group named "How the coach reaches an AI". The ChatGPT button says "Continue with ChatGPT" (text only, no logo) and has the same prominence as "Sign in with GitHub". Neither plan route shows a cushion card: every state is lines and links, as in screens-chosen.
2. Pressing it sets `GptState == Waiting`, opens the browser, and shows "Finish signing in in your browser" with "Open it again" and "Cancel". Cancel returns to the previous state with no error.
3. A callback with `chatgpt.tokens.use.direct` granted gives `SignedIn` with `GptPlanUsage == true`. The row shows the email, "Takes count against your ChatGPT plan.", "Manage usage" (opens chatgpt.com/settings/usage) and "Sign out".
4. Granted scopes without `chatgpt.tokens.use.direct`: still signed in, `GptPlanUsage == false`, the line "Plan usage is off, so your plan can't pay for takes.", "Turn on plan usage" (re-runs with `prompt=consent`) and "Use an API key" (moves to OpenAI's key fields). Save is blocked with "Turn on plan usage first, or use an API key."
5. Errors: access_denied → "Sign-in was cancelled on ChatGPT.", unusable callback/registration → "ChatGPT didn't finish the sign-in.", network → "Couldn't reach ChatGPT. Check your connection." Each comes with "Try again". `subscription_sharing_user_not_eligible` → "<email>'s ChatGPT plan can't be used in apps." with "Use an API key".
6. 429 `subscription_sharing_usage_limit_exceeded` on a take gives `TakeState.UsedUp`.
   - The note says "Your ChatGPT plan's limit is reached." with the hero actions "Manage usage" (opens chatgpt.com/settings/usage) and "Use an API key" (opens Settings with OpenAI picked).
   - There is no countdown, no reset time and no automatic retry.
   - Settings shows the same line in Marigold with "Manage usage", "Use an API key" and "Sign out".
   - The app never switches to the API key by itself.
6a. Signed in with plan usage off: the main window note is "Turn on plan usage in Settings and {coach} has a take on every game." with the action "Turn on plan usage" (opens Settings).
6b. Eligibility is checked at sign-in, so the 403 not-eligible state shows in Settings straight away.
7. 401 `subscription_sharing_invalid_user` / `chatpass_v2_*` / refresh failures give `TakeState.BadKey`, note "ChatGPT signed you out. Sign in again in Settings.", action "Sign in again".
8. Sign out is pending until Save, with Undo. Save then drops the ChatGPT tokens and keeps any API key.
9. Tokens are saved only DPAPI-encrypted and never logged. The ID token's email is shown, and `sub` is the identity.
10. Every stage renders at 600×720 and 480×720 (scrolled to the AI section) and at full height, with nothing clipped and every button keyboard-reachable. The main window stages render at 960×680 and 720×680.

## Branding

- No official OpenAI/ChatGPT logo asset was downloaded or used. research.md says the compact form "may use the ChatGPT logo" only as approved OpenAI branding. I found no asset in the repo and no clear usage permission, so the button is text only: "Continue with ChatGPT". That label is one of the two that OpenAI documents.
- No new art is needed.

## Decided (2026-12-21, see README Decision)

- No plan name is shown.
- Eligibility is checked at sign-in.
- Model: the first `GET /v1/models` entry with `visibility == "list"`, with no picker.
- Loopback is `http://127.0.0.1:1455/auth/callback`, falling back to any free port.
- Sign out is local only.
- Remaining assumption: the limit state shows in Settings only after a take hit it, and clears on the next successful take or a new sign-in.
