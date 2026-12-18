# Brief: copilot-signin

**Request:** let players use their GitHub Copilot plan for the coach instead of an API key. They sign in with our GitHub App through GitHub's device flow, the user token goes to the official Copilot SDK for .NET ("OAuth GitHub App" auth method), and usage counts against the player's own Copilot allowance. Never call the private `copilot_internal` endpoint.

- Type: feature
- Issue: #22 "Sign in with GitHub Copilot" (background and the per-provider verdict are in #20)
- Branch: `feature/copilot-signin`, worktree `couch-debrief.feature-copilot-signin`
- Base SHA: `9a4fc39` (origin/main; the provider pills from #24 are already there)
- Chosen variant: **A, code card** (approved 2026-12-18, README `## Decision (2026-12-18)`). Reference screens: `screens-chosen/` (stages 01-15 at 600x720, 480x720, 600-full). The prototype patch still contains B and C: implement only A and drop all B/C code (the B row and its "Or use an API key" pills, the C block, `IsB`, `IsC`, `IsAorC`, `ShowCopilotC`, `CopilotRowTitle`, `CopilotRowLine`, `ShowUseCopilot`, `UseCopilotCommand`, `NoProviderLine`'s B text, `Border.who.picked`, C's auto copy/open in `SignIn`).

## Decisions (2026-12-18)

- Variant A. GitHub Copilot is the first of five provider pills.
- **Bundle the runtime**: keep the package's build-time download (~118 MB win-x64), build with `RuntimeIdentifier` win-x64, ship the GitHub Copilot CLI License text (third-party notices), and cache the download in CI.
- `Microsoft.Copilot.SDK` pinned to one exact version: 2.0.15, or a newer 2.0.x patch if one exists at build time.
- Model is always `auto`; no model picker.
- Tokens: if GitHub returns a refresh token (the app has expiring user tokens), refresh without a client secret through the SDK's `TokenProvider`; otherwise use the token as is. Handle both.
- The signed-in line shows the plan name only if the SDK reports it; otherwise "Takes count against your Copilot plan."
- Sign out deletes the token locally only, on Save (revoking needs a client secret we don't have).
- **Main window in this change**: Copilot wording for an expired or revoked sign-in and for a used-up monthly allowance (see Affected areas).
- An organization policy that blocks Copilot shows the same "no plan" message.
- Token stored with the unchanged `ApiKeyProtector` (DPAPI) in `Settings.CopilotTokenProtected`; the SDK runs with `Mode = Empty` and every tool permission denied.
- Copilot Free is not tested live, so no copy promises it works. Michał tests with a real account before merge; the PR says so.

## Facts (checked 2026-12-18)

**The SDK was renamed.** `github/copilot-sdk` now redirects to `microsoft/copilot-sdk`. The old NuGet `GitHub.Copilot.SDK` (last version 1.0.34, 2026-11-14) is deprecated in favour of **`Microsoft.Copilot.SDK`** (MIT, namespace `Microsoft.Copilot`). Latest stable is **2.0.15** (2026-12-16), with a release every 1 to 3 days; targets `net10.0` and `netstandard2.0`. The repo README says the package is "generally available", not preview. The docs.github.com SDK pages still show the v1 API (`CopilotClientOptions.GitHubToken`, `SessionConfig`), so they are stale: use the repo README and the package XML docs. Pin an exact version.

**v2 API.** The sketch below follows the README, the XML docs and the E2E tests; it has not been compiled here.

```csharp
await using var client = new CopilotClient(new CopilotClientOptions {
    Mode = CopilotClientMode.Empty,                       // a chat, no built-in file/shell tools (CodingAgent turns those on)
    GitHub = new ClientGitHubOptions { Token = userToken, UseLoggedInUser = false } }); // false also ignores GH_TOKEN etc.
await client.StartAsync();
var auth = await client.GetAuthStatusAsync();            // IsAuthenticated, Login, AuthType, StatusMessage
await using var session = await client.CreateSessionAsync(new CreateSessionOptions {
    Model = "auto",
    SystemMessage = new SystemMessageConfig { Mode = SystemMessageMode.Append /* check the replace mode's name */, Content = system },
    // Rotating tokens: GitHub = new SessionGitHubOptions { TokenProvider = async _ => GitHubTokenProviderResult.FromToken(new GitHubToken { AccessToken, ExpiresIn }) }
    Permissions = new SessionPermissionOptions { OnRequest = /* deny everything */ } });
var reply = await session.SendAndWaitAsync(new MessageOptions { Prompt = user }, TimeSpan.FromSeconds(60));
var text = reply?.Data.Content;
```

- `client.ListModelsAsync()` returns the models available to the user. `client.Rpc.Account.*` has list, getQuota and logout.
- With `TokenProvider` the runtime asks for a fresh token when 1 hour or less is left, and only before a call that needs it. It has no timer and does not retry on 401.
- The SDK could also run the device flow itself: set `ClientGitHubOptions.ClientId` and call `Rpc.Account.Authenticate.Begin/Advance`. It then stores the credentials in its own keychain or `~/.copilot`, which breaks the requirement to store the token like the API key. **Run the device flow ourselves** and pass the token in.

**Sidecar / runtime (how the "Copilot CLI" gets on the machine).**
- No separate install and no Node.js. In v2 a native runtime loads in-process by default (`RuntimeConnection.ForInProcess()`).
- The NuGet package does not contain the runtime. Its `build/Microsoft.Copilot.SDK.targets` **downloads it at build time** for the build's RID: `github-copilot-<CopilotCliVersion>-win32-x64.tgz` from `github.com/github/copilot-cli/releases`, version 1.0.128 for SDK 2.0.15, checked against `SHA256SUMS.txt`. The download is about 118 MB compressed for win-x64 (125 MB for arm64). The build produces `copilot-runtime.exe`, `runtime.node` and `copilot_runtime.dll`.
- What this means for us:
  1. We ship it: the release build carries the runtime, and the installer and download grow by roughly 100+ MB.
  2. Every clean build and CI run downloads about 118 MB. Cache it, or mirror it with `CopilotCliReleaseBaseUrl`.
  3. Builds need an explicit `RuntimeIdentifier` (win-x64; win-arm64 if we ship it).
  4. We must include the GitHub Copilot CLI License text. It allows redistributing unmodified copies only inside an app with material functionality of its own.
- Escape hatches: `CopilotSkipCliDownload=true` with `CopilotCliBinaryPath`, or at runtime `RuntimeConnection.ForSpawnedStdio(path)` / `COPILOT_CLI_PATH`. This is how we could offer "use your installed Copilot CLI" (`winget install GitHub.Copilot`) instead of bundling.

**Device flow (our GitHub App, client id `Iv23liNvF1ARr9mxm6Kn`, Device Flow enabled, no client secret).**
1. `POST https://github.com/login/device/code` with `client_id` returns `device_code`, `user_code` (e.g. `WDJB-MJHT`), `verification_uri` (`https://github.com/login/device`), `expires_in` (900 s) and `interval`.
2. Poll `POST https://github.com/login/oauth/access_token` with `client_id`, `device_code` and `grant_type=urn:ietf:params:oauth:grant-type:device_code`. Errors:
   - `authorization_pending`: keep polling.
   - `slow_down`: add 5 s to the interval.
   - `expired_token`: the code expired.
   - `access_denied`: the player cancelled.
   - `device_flow_disabled`, `incorrect_client_credentials`, `incorrect_device_code`: our bug, shown as a generic failure.
3. Success returns a `ghu_` token. If "expire user authorization tokens" is on, it also returns `expires_in` 28800 (8 h), a `ghr_` refresh token and `refresh_token_expires_in` (6 months).
4. Refresh: `grant_type=refresh_token` on the same endpoint. `client_secret` is "required unless the user access token was generated using the device flow", so we can refresh without a secret. Each refresh invalidates the old pair. `bad_refresh_token` means the player must sign in again.
- Supported token types: `ghu_`, `gho_` and `github_pat_`. Classic `ghp_` tokens are not supported.

**Copilot Free.**
- docs.github.com "plans" says "All plans include Copilot CLI and the Copilot app", Free included.
- Billing is now GitHub AI Credits (1 credit = $0.01, per token). Free and Student get an unpublished allowance, reset at 00:00 UTC on the 1st. Pro gets 1,000 base + 500 flex credits; Pro+ gets 7,000.
- **Free and Student get "auto model selection only"**, so the Copilot path always sends `auto` and has no Model field.
- An org admin can disable the CLI by policy; that may also block the SDK (unverified).
- Delegated billing: copilot-sdk#182 was closed 2026-10-26. A maintainer confirmed that passing each user's OAuth token bills that user's own subscription.

**Errors from the SDK.**
- Not signed in: `errorType: "authentication"`, `errorCode: "no_account"`.
- Bad token: `CreateSessionAsync` throws with "401 Unauthorized".
- Session errors: `errorType` "quota" and "rate_limit", with `statusCode`.
- Transport failure: `IOException`. RPC errors: `RemoteRpcException` with `ErrorCode`.
- Not documented: "user has no Copilot plan", "token revoked" and offline. Expect 401/403 or a "quota" error; **must be confirmed with a live account**.

Sources:
- https://github.com/microsoft/copilot-sdk (README, dotnet/README.md, docs/auth/authenticate.md, docs/setup/github-oauth.md, docs/troubleshooting/debugging.md, docs/features/streaming-events.md, dotnet/test/E2E)
- https://api.nuget.org/v3-flatcontainer/microsoft.copilot.sdk/index.json
- https://www.nuget.org/packages/GitHub.Copilot.SDK
- https://github.com/github/copilot-cli/blob/main/LICENSE.md
- https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/generating-a-user-access-token-for-a-github-app
- https://docs.github.com/en/apps/creating-github-apps/authenticating-with-a-github-app/refreshing-user-access-tokens
- https://docs.github.com/en/copilot/get-started/plans
- https://docs.github.com/en/copilot/concepts/billing-and-usage/individuals/billing
- https://docs.github.com/en/copilot/how-tos/copilot-cli/set-up-copilot-cli/authenticate-copilot-cli
- https://github.com/microsoft/copilot-sdk/issues/182

## Behaviour (all variants)

1. **GitHub Copilot is one more provider in the AI coach section.**
   - A and C: a fifth pill, placed first.
   - B: its own row above the key pills, with "Or use an API key" between them.
   - Picking it hides the endpoint, key and model fields. The model is always `auto`.
   - The saved API key, endpoint and model are kept, so switching back to a key provider finds them unchanged.
2. **Sign in with GitHub:**
   1. Request a device code. Shows "Getting a codeâ€¦" with the button disabled.
   2. Show the code. In A and B: a 30 px Fredoka code with "Copy code" (becomes "Copied") and "Open GitHub" (opens `verification_uri`). In C, one click copies the code and opens the page, and the section says "Paste WDJB-MJHT in the GitHub page that just opened. It's on your clipboard." with links "Open GitHub again", "Copy the code again" and "Cancel".
   3. Show a thin progress bar with "Waiting for you to approve it on GitHubâ€¦" and Cancel.
   4. After approval, "Checking your Copilot planâ€¦" while the SDK starts and `GetAuthStatusAsync` plus a test call confirm the account can use Copilot.
   5. Signed in: the login, then "Copilot Pro. Takes count against your plan.", or "Takes count against your Copilot plan." when the plan name is unknown. Sign out is next to it.
3. **Errors.** Each is an inline Marigold line in the section with a retry button. The main window state is unchanged.
   - No plan (also an org policy that blocks Copilot): "mika-flips has no Copilot plan on GitHub." plus a "See Copilot plans" link to https://github.com/settings/copilot and "Try again".
   - Code expired: "The code expired before it was entered." with "Get a new code".
   - Denied: "Sign-in was cancelled on GitHub." with "Sign in with GitHub".
   - Offline: "Couldn't reach GitHub. Check your connection." with "Try again".
4. **Save.**
   - With Copilot picked and not signed in, Save is blocked: "Sign in with GitHub first, or pick an API key provider."
   - While waiting: "Finish signing in on GitHub first."
   - Signed in, Save writes `UseCopilot = true`, the token encrypted with `ApiKeyProtector.Protect` (DPAPI, CurrentUser, exactly like the key), and the login.
5. **Sign out** works like Forget key. The section says "mika-flips is signed out when you save." with Undo. Save drops the token. Cancel keeps it. No GitHub revocation, since revoking needs the client secret (open question).
6. **Signed in, but a key provider picked.** The Copilot token stays saved. B shows the account row with "Use Copilot". A and C show the Copilot pill unpicked, and picking it shows the signed-in row again.
7. Nothing here calls `copilot_internal`. Only the device-flow endpoints and the SDK are used.

## Affected areas and files

| Area | File | Change |
|---|---|---|
| Settings record | `src/CouchDebrief.Core/Settings.cs` | new `UseCopilot` (bool), `CopilotTokenProtected` (DPAPI base64, same as `AiKeyProtected`; real build stores access + refresh token and expiry together), `CopilotLogin`. `AiBaseUrl`/`AiModel`/`AiKeyProtected` unchanged |
| Key storage | `src/CouchDebrief.App/ApiKeyProtector.cs` | **unchanged**; reused for the token (`Protect`/`Unprotect`) |
| Providers | `src/CouchDebrief.App/ViewModels/AiProvider.cs` | `AiProvider.Copilot` ("GitHub Copilot", model `auto`, `IsCopilot`); not part of `FromUrl`/`FromKey` |
| Settings VM | `SettingsViewModel.Provider.cs` (init from `UseCopilot`; Copilot keeps endpoint/model; no key warning; `BlockSave` delegates), `SettingsViewModel.cs` (`InitCopilot`, Save writes the three fields), new `SettingsViewModel.Copilot.cs` (`CopilotState`, `DeviceCode`, `CopilotAccount`, `CopilotSignInException`, `RequestCode`/`AwaitApproval`/`CheckPlan`/`CopyText` delegates, Sign in / Cancel / Copy / Open / Sign out / Undo / Use Copilot commands) | |
| Settings window | `src/CouchDebrief.App/Views/SettingsWindow.axaml` (AI coach section; `Border.who.picked`, `SelectableTextBlock.code` styles), `SettingsWindow.axaml.cs` (clipboard wiring) | |
| New: device flow | new `src/CouchDebrief.App/GitHubDeviceFlow.cs` (or similar) | request code, poll with `interval`/`slow_down`, map errors to `CopilotState`, refresh token (no secret) |
| New: Copilot client | new `src/CouchDebrief.App/CopilotCoach.cs` (or a branch in `CoachClient`) | `CopilotClient` (`Mode = Empty`, token via `TokenProvider` that refreshes), one session per take with the system prompt from `CoachPrompt`, model `auto`, all tool permissions denied; map SDK errors to `TakeState` |
| AI client | `src/CouchDebrief.App/CoachClient.cs` | `AskAsync`/`AskSessionAsync` route to Copilot when `settings.UseCopilot` |
| App wiring | `src/CouchDebrief.App/App.axaml.cs` | real delegates for the Settings VM; `AskCoach`/`AskSession` pass the token, not the key; refreshed tokens are re-saved (encrypted) |
| Main window (in this change, not prototyped) | `src/CouchDebrief.App/ViewModels/MainViewModel.cs`: `NeedsKey` (~l.120) is false with `UseCopilot` + a token; with Copilot, `TakeState.BadKey` reads "GitHub signed you out. Sign in again in Settings." (action "Sign in again", opens Settings) instead of "The AI endpoint turned your key down."; a used-up monthly allowance gets its own line, "Your Copilot allowance is used up until the 1st." (no auto retry); `MainWindow.axaml` no-key card may name Copilot as the no-key option | |
| Project | `src/CouchDebrief.App/CouchDebrief.App.csproj` | `PackageReference Microsoft.Copilot.SDK` pinned; `RuntimeIdentifier` win-x64; license file for the runtime; CI cache for the ~118 MB download (`.github/workflows/*`, `build.cake`) |
| Docs | `README.md`, third-party notices | Copilot CLI License text; how sign-in works |
| Tests | `tests/CouchDebrief.Tests/SettingsProviderTests.cs`, `ScreenshotTests.cs` (`Settings_provider_pills_render` asserts exactly four pills in group `provider`: becomes five in A/C), `CoachClientTests.cs`, new device-flow tests with a fake `HttpMessageHandler` | |

Prototype-only (drop when implementing): the `PROTO_VARIANT`/`PROTO_STATE`/`PROTO_FAIL` branch in `App.axaml.cs`, `Variant`/`IsA`/`IsB`/`IsC`/`IsAorC`/`VariantName`/`Next/PrevVariant`/`ProtoOn`, the floating switcher and the â†/â†’ handler, the unchosen variants' XAML, `tests/CouchDebrief.Tests/PrototypeCopilotSigninStages.cs`.

## Acceptance criteria

- `new SettingsViewModel(new Settings())`: `IsCopilotProvider = true` gives `ShowKeyFields == false`, `State == SignedOut`; `AiBaseUrl`/`AiModel` unchanged.
- Sign-in with fakes: `SignInCommand` â†’ `Starting`; code arrives â†’ `Waiting`, `UserCode == "WDJB-MJHT"`; approval â†’ `Checking`; plan â†’ `SignedIn`, `CopilotLogin` set. (C variant only: `CopyText` and `OpenUrl` got the code and `https://github.com/login/device` on the code's arrival.)
- `AwaitApproval` throwing Expired / Denied, `CheckPlan` throwing NoPlan, `RequestCode` throwing `HttpRequestException` give `Expired` / `Denied` / `NoPlan` / `Offline` with the copy above.
- Copilot picked, not signed in: Save does not raise `Saved`, `Error` is set. Signed in: Save gives `UseCopilot == true`, `CopilotLogin == "mika-flips"`, `CopilotTokenProtected` non-empty and not the plain token; `AiKeyProtected` unchanged.
- Saved signed-in settings with an OpenAI key: Sign out, pick OpenAI, Save â†’ `UseCopilot == false`, `CopilotTokenProtected == null`, `AiKeyProtected` kept.
- `ApiKeyProtector.cs` unchanged; no request to any `copilot_internal` URL (assert in the device-flow handler tests).
- Device flow: `slow_down` adds 5 s; `authorization_pending` keeps polling; stops at `expires_in`.
- Settings renders at 600Ã—720, 480Ã—720 and full height for every stage, nothing clipped (`Open` helper); provider group has `AutomationProperties.Name`; code has `AutomationProperties.Name`; every button keyboard-reachable.
- Main window: with `UseCopilot` and a token, `NeedsKey` is false and a take is asked through the Copilot path (fake); a Copilot auth failure shows "GitHub signed you out. Sign in again in Settings."; a quota error shows the allowance line and does not retry.
- No UI copy claims Copilot Free works.
- The release build contains the Copilot runtime for win-x64 and the GitHub Copilot CLI License text.

