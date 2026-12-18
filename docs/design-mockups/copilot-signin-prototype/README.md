# Prototype: copilot-signin (issue #22)

Let players sign in with GitHub and use their own Copilot plan for the coach instead of pasting an API key. Sign-in uses GitHub's device flow with our GitHub App, and the official Copilot SDK for .NET does the AI calls.

Facts, sources, the SDK rename, how the Copilot runtime gets on the machine, and affected files: [brief.md](brief.md).

## Run it live

```powershell
# from the repo root, on a checkout of 9a4fc39
git apply docs/design-mockups/copilot-signin-prototype/prototype.patch
$env:PROTO_VARIANT = "A"        # A, B or C. The switcher (top right) and the left/right arrow keys change it live
$env:PROTO_STATE = "fresh"      # fresh (default), signedin (Copilot saved as mika-flips), openai (an OpenAI key saved)
$env:PROTO_FAIL = ""            # noplan, expired, denied or offline: the next sign-in ends that way
dotnet run --project src/CouchDebrief.App
```

With `PROTO_VARIANT` set, the app opens only the Settings window, on made-up settings held in memory.
- Nothing is read from or written to `%APPDATA%\CouchDebrief` and no replays are read.
- **Nothing calls GitHub.** The device code (`WDJB-MJHT`) is fake. "Approval" happens by itself after 6 s, and the plan check takes 1.2 s.
- "Open GitHub" and variant C's one click open the real github.com/login/device page in your browser. Don't enter the fake code there.
- "Copy code" writes to your real clipboard.
- Save and Cancel close the window.

**Without `PROTO_VARIANT` the normal app starts on your real settings and replays.**

Revert with `git apply -R docs/design-mockups/copilot-signin-prototype/prototype.patch`.

Re-capture: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeCopilotSigninStages"`. This now renders only the chosen variant A into `screens-chosen/copilot-<nn>-<stage>-<size>.png` (B and C screens were deleted; the patch still contains their code for a live look). The sizes are the Settings window's: `600x720` (its default size) and `480x720` (its minimum width), both scrolled to the AI section, plus `600-full`, the whole window. The 960Ã—680 and 720-wide sizes belong to the main window, which this feature does not change in the prototype.

## Variants

- **A, code card.** "GitHub Copilot" is the first of five pills.
  - Picking it replaces the key, endpoint and model fields with a "Sign in with GitHub" button and one quiet line.
  - While signing in, a cushion holds the code in large Fredoka, "Copy code", "Open GitHub", a thin progress bar and Cancel.
  - Signed in: a cushion row with the login, the plan line and "Sign out", in the same shape as the "You" row.
  - Every step is explicit and the code is easy to read off a second monitor.
- **B, plan first.** Copilot is not a pill. It is a cushion row at the top of the section, "Use your GitHub Copilot plan / No key to paste. Copilot Free works too.", with its own Sign in button. Below it come "Or use an API key" and the usual four pills.
  - The code card, errors and sign-out open inside that row.
  - The row gets the Shell border when Copilot is the pick.
  - Signed in with a key provider picked, the row shows the login and "Use Copilot".
  - This variant pushes players toward the no-key route hardest.
- **C, one click.** A fifth pill as in A, but "Sign in with GitHub" copies the code and opens github.com/login/device in one go.
  - The section only says "Paste **WDJB-MJHT** in the GitHub page that just opened. It's on your clipboard." with the links "Open GitHub again", "Copy the code again" and "Cancel".
  - Signed in is a single line: "Signed in as **mika-flips** Â· Copilot Pro. Takes count against your plan.", then "Sign out".
  - This is the fewest controls of the three. It opens the browser without asking.

Stages (`screens-chosen/` holds A; stage 05 never existed for C):

| Stage | What it shows |
|---|---|
| 01 fresh | nothing picked |
| 02 picked, signed out | |
| 03 getting code | pending |
| 04 code shown | waiting for approval |
| 05 code copied | A and B only; C copies on its own |
| 06 checking plan | |
| 07 signed in | |
| 08 save signed out | Save is blocked |
| 09 no plan | |
| 10 code expired | |
| 11 denied | |
| 12 offline | |
| 13 saved signed in | the window reopened later |
| 14 sign out | pending until Save, with Undo |
| 15 signed in, key provider picked | |

### Screenshots

Chosen variant A: [screens-chosen/](screens-chosen/) (B and C were not kept).

## Motion (planned for the build; the prototype switches without animation)

- Pills and B's row border switch at once, as the other pills and tone rows do.
- Sign in: the button label changes to "Getting a codeâ€¦" only after 180 ms, so a fast reply doesn't flicker.
- The code card (A, B) or the paste line (C) fades in and rises 8 px over 200 ms (`CubicEaseOut`).
- The thin indeterminate bar is the only looping motion, and only while waiting or checking.
- Signed in: the account row fades in over 200 ms, replacing the card. Nothing else celebrates.
- Errors and the "signed out when you save" line fade in over 240 ms. No shake.

## Copy changed at finalize

Copilot Free is untested, so no line promises it: the hint is "Uses your own Copilot plan. No key to paste.", the no-plan line is "mika-flips has no Copilot plan on GitHub." and its link is "See Copilot plans" (was "Get Copilot Free").

## Open questions (answered in Decision above)

1. Which variant: A (code card), B (plan first, its own row) or C (one click, auto copy and open)?
2. **The SDK was renamed.** `GitHub.Copilot.SDK` is deprecated and the replacement is `Microsoft.Copilot.SDK` 2.0.15 (MIT; the repo moved to microsoft/copilot-sdk). It is now marked generally available, not preview. OK to build on it, pinned to an exact version?
3. **The Copilot runtime gets bundled.** The package downloads about 118 MB from github/copilot-cli releases at build time for each RID, so the installer grows by roughly that much. It works with no separate install and no Node. We would have to ship the Copilot CLI License text. Alternatives:
   - Ask players to `winget install GitHub.Copilot` and point the SDK at that binary.
   - Offer both.
   Bundle (assumed) or require an install?
4. **Copilot Free.** GitHub's plans page says every plan, Free included, gets Copilot CLI, with "auto model selection only" and an unpublished monthly credit allowance. Not tested with a real Free account. Can you test sign-in with a Free account once it is built? Until then the copy says "Copilot Free works too".
5. **GitHub App permission.** No doc says whether a `ghu_` token from a third-party GitHub App needs a permission (for example "Copilot Requests") to use Copilot. This needs a live test with our App (`Iv23liNvF1ARr9mxm6Kn`). Is "Expire user authorization tokens" on? If it is, we keep a refresh token, refreshed without a secret (allowed for device-flow tokens), and the player signs in again every 6 months.
6. **No model choice on Copilot.** We always send `auto`, because Free only allows auto. Should paid plans get a model picker from `ListModelsAsync()`? Assumed no.
7. **Plan name.** The signed-in line shows "Copilot Pro" only if the SDK reports the plan, and it is unclear whether it does (`copilotUser` metadata). Without it the line says "Takes count against your Copilot plan."
8. **Sign out.** Sign out deletes the token locally on Save. Revoking it on GitHub needs the client secret, which we don't have, so the grant stays listed under the player's GitHub "Authorized GitHub Apps" until they revoke it there. Is that acceptable?
9. **Main window (not prototyped).** Copilot-specific wording for:
   - an expired or revoked sign-in, e.g. "GitHub signed you out. Sign in again in Settings." in place of "The AI endpoint turned your key down."
   - a used-up monthly allowance (map to the rate-limited state, or a new "Your Copilot allowance is used up until the 1st"?)
   Same issue or a follow-up?
10. **Org policy.** Players whose Copilot comes from an org may be blocked by org policy, either on the CLI or on third-party apps. Show the same "no plan" message, or a separate "Your organization turned this off"?
11. **Privacy.** The token is stored with DPAPI like the API key (assumed sufficient). The SDK runs a native runtime in-process with all tools denied (`Mode = Empty`, permission handler denies everything). OK?

Substitution note: the impeccable `shape` interview could not run, because this was a subagent with no way to ask you. The design decisions above were inferred from the issue, PRODUCT.md and DESIGN.md, and are listed as open questions.

## Decision (2026-12-18)

- Chosen variant: **A** (code card; GitHub Copilot is the first of five provider pills). Approved by MichaÅ‚ 2026-12-18.
- Runtime bundling: **bundle** the Copilot runtime that Microsoft.Copilot.SDK downloads at build time (~118 MB win-x64); include the GitHub Copilot CLI License text; CI caches the download. (Michał, 2026-12-18)
- Defaults chosen by the coordinator (Michał may change them in PR review):
  - Build on Microsoft.Copilot.SDK, pinned to one exact version (2.0.15 unless a newer patch exists at build time).
  - Model is always uto (no model picker in this change).
  - If GitHub returns a refresh token (app has expiring user tokens), refresh it without a client secret; otherwise the token is used as is. Handle both.
  - Signed-in line shows the plan name only if the SDK reports it; otherwise "Takes count against your Copilot plan".
  - Sign out deletes the token locally only (revoking needs a client secret we don't have).
  - Main window gets Copilot wording for expired sign-in and used-up monthly allowance in this same change.
  - Organization policy blocking Copilot shows the same "no plan" message.
  - Token stored with the unchanged ApiKeyProtector (DPAPI) in Settings.CopilotTokenProtected; SDK runs with all tools denied.
  - Copilot Free: not tested live; copy must not promise it works. Michał will be asked to test with a real account before merge.


- Base moved to 9a4fc39 before implementing: the new main commits (landing page site/, Pages workflow, ScreenshotTests tweak) don't touch the settings UI; ignored.

- Fixed along the way (2026-12-18): empty animation wrappers adding gaps (AI and You sections); SDK start/session errors not classified; sign-in not cancelled when Settings closes; failed re-sign-in dropping the saved token; crash on a late answer after Cancel; Save overwriting a refreshed token; single-file publish hiding the runtime (csproj target KeepCopilotRuntimeOutOfSingleFile).
- Changed from the decision: token refresh is done by the app before each take, since the SDK's TokenProvider is evaluation-only in 2.0.15.
- copilot_internal rule means our own code never calls it; the official bundled runtime may call GitHub's endpoints itself. State this in the PR.
