# Prototype: chatgpt-sign-in (issue #23)

Let players sign in with ChatGPT so their Plus or Pro plan pays for the coach, next to "GitHub Copilot" and the API keys.

- Facts and sources: [research.md](research.md).
- Affected files and acceptance criteria: [brief.md](brief.md).

## Run it live

```powershell
# from the repo root, on a checkout of 73fa6c8
git apply docs/design-mockups/chatgpt-sign-in-prototype/prototype.patch
$env:PROTO_VARIANT = "A"        # A, B or C. The switcher (top right) and the left/right arrow keys change it live
$env:PROTO_STATE = "fresh"      # fresh (default), signedin, planoff, limit, openai
$env:PROTO_FAIL = ""            # cancelled, failed, offline, noteligible or planoff: the next sign-in ends that way
dotnet run --project src/CouchDebrief.App
```

With `PROTO_VARIANT` set, the app opens only the Settings window, on made-up settings in memory. Nothing is read from or saved to disk, and nothing calls OpenAI.

- "Continue with ChatGPT" opens no browser. The fake sign-in finishes on its own after 5 s as mika.flips@gmail.com.
- "Open it again" and "Manage usage" open the real auth.openai.com and chatgpt.com/settings/usage pages. The first one shows an error page, because the prototype sends no real parameters.
- "Turn on plan usage" always succeeds.

Without `PROTO_VARIANT`, the normal app starts on your real settings.

Revert with `git apply -R docs/design-mockups/chatgpt-sign-in-prototype/prototype.patch`.

Re-capture: `dotnet test tests/CouchDebrief.Tests --filter "FullyQualifiedName~PrototypeChatgptSignInStages"`. It now renders only the chosen variant B into `screens-chosen/`:

- `chatgpt-<nn>-<stage>-<size>.png` and `copilot-<nn>-<stage>-<size>.png`, at the Settings window's `600x720` and `480x720` (both scrolled to the AI section) and `600-full`.
- `main-<nn>-<stage>-<size>.png` for the main window at `960x680` and `720x680`.

The A and C screens were deleted. Their code stays in the patch for a live look only.

## Variants

- **A, sixth pill.** "ChatGPT" is the first of six provider pills, the same size as the others. Picking it shows "Continue with ChatGPT" and one quiet line.
  - While waiting: a cushion with "Finish signing in in your browser", a thin progress bar, "Open it again" and "Cancel".
  - Signed in: a cushion row in the same shape as Copilot's and "You". It holds the email, the status line, the links ("Manage usage", or "Turn on plan usage" / "Use an API key") and "Sign out".
  - It matches the Copilot sign-in exactly.
- **B, plans first.** The pills split into two labelled rows: "Your plan" (ChatGPT, GitHub Copilot) and "API key" (OpenAI, Anthropic, Gemini, Custom).
  - ChatGPT has no card: its states are plain lines. For example "Signed in as **mika.flips@gmail.com**." with the links Manage usage, Use an API key and Sign out in one row.
  - The grouping says what the player brings, a plan or a key, with no extra copy. It uses the fewest boxes.
- **C, inside OpenAI.** There is no new pill. Picking OpenAI offers "Continue with ChatGPT" first, with "Use an API key instead" under it. The key route has "Continue with ChatGPT instead" over the key fields.
  - It uses the same card as A.
  - The pill count stays at five. It fits how OpenAI presents it: the plan, with your own key as the fallback.
  - The risk: Copilot is a pill while ChatGPT is not, so the two plan routes look different.

## Stages

Settings, each at 600x720, 480x720 and 600-full:

| nn | Stage |
|---|---|
| 01 | fresh, nothing picked |
| 02 | picked, signed out |
| 03 | browser opened, waiting |
| 04 | signed in, plan usage on |
| 05 | signed in, plan usage not granted |
| 06 | turning plan usage on (waiting again) |
| 07 | plan limit reached (429) |
| 08 | cancelled on ChatGPT |
| 09 | sign-in failed |
| 10 | offline |
| 11 | account not eligible (403) |
| 12 | Save while signed out (blocked) |
| 13 | reopened later, signed in |
| 14 | sign out pending, with Undo |
| 15 | "Use an API key" pressed from plan-off |

Main window, all variants:

| nn | Stage | Note | Actions |
|---|---|---|---|
| 16 | `take-plan-limit` (429) | "Your ChatGPT plan's limit is reached." | "Manage usage", "Use an API key" |
| 17 | `take-signed-out` (401) | "ChatGPT signed you out. Sign in again in Settings." | "Sign in again" |
| 18 | `take-plan-usage-off` | "Turn on plan usage in Settings and John has a take on every game." | "Turn on plan usage" |

GitHub Copilot as plain lines (B, approved), in `screens-chosen/copilot-*`:

| nn | Stage |
|---|---|
| 01 | picked, signed out |
| 02 | getting code |
| 03 | code shown |
| 04 | code copied |
| 05 | checking plan |
| 06 | signed in |
| 07 | no plan |
| 08 | code expired |
| 09 | denied |
| 10 | offline |
| 11 | reopened, signed in |
| 12 | sign out pending |

## Motion (planned; the prototype captures still frames)

Under B (approved) both plan routes are lines, not cards. Their states swap with a 160 ms opacity fade (no rise). The only looping motion is the thin bar while waiting. The A/C notes below are for reference.


- The pills switch at once, as today.
- The waiting card (A, C) fades in and rises 8 px over 200 ms (`reveal`, CubicEaseOut). B's lines swap at once.
- The thin indeterminate bar is the only looping motion, and only while waiting.
- Signed in: the account row fades in over 200 ms (`fade`).
- Errors and "signed out when you save" fade in over 240 ms (`fade-slow`). No shake.

## Open questions

1. Which variant: A (sixth pill), B (plans first) or C (inside OpenAI)? If B, should the Copilot panel also move to inline lines, to match?
2. Should the button carry the ChatGPT logo? OpenAI's branding allows the logo only as approved assets. None is in the repo and I found no clear permission, so the prototype uses the text label "Continue with ChatGPT".
3. Plan name: show "ChatGPT Plus/Pro" if the ID token carries it? Not confirmed in the docs read, so it is assumed no.
4. Eligibility (`subscription_sharing_user_not_eligible`, e.g. a Free account): probe at sign-in (one cheap call) so Settings can say it at once, or let the first take hit it? Probing at sign-in is assumed.
5. Model: the first listed model from `GET /v1/models`, with no picker (as Copilot uses `auto`). OK?
6. Limit reached: Settings shows it only after a take hit the 429, and it clears on the next success. Should the main window also offer "Use an API key" (a second action), or only "Manage usage"? Only "Manage usage" is assumed: one action.
7. Plan usage off: the main window currently falls back to the "Add an AI key" note. Should it say "Turn on plan usage in Settings" instead?
8. Sign out deletes tokens locally. OpenAI does not notify the app when the player disconnects it on chatgpt.com, so the next take gets a 401 and shows "ChatGPT signed you out". OK?
9. Loopback port: fixed 1455 with a fallback range, or any free port? Only the port may vary between sign-ins.

Substitution note: the impeccable `shape` interview could not run, because this was a subagent with no way to ask. The decisions above were inferred from the issue, research.md, PRODUCT.md and the shipped Copilot sign-in (variant A of copilot-signin), and are listed as open questions.

## Decision (2026-12-21)

Michał approved **variant B ("plans first")** on 2026-12-21 ("B akceptuje"). He accepted the defaults below
without changes (they were posted with the variants and he did not object).

- Layout: AI coach pills in two labelled rows, "Your plan" (ChatGPT, GitHub Copilot) and "API key" (OpenAI,
  Anthropic, Gemini, Custom). ChatGPT's states are plain lines with links, as in the B screens.
- The GitHub Copilot panel becomes plain lines too, matching ChatGPT under B (coordinator's call for
  consistency; behaviour of the Copilot sign-in itself does not change).
- Button is text only, "Continue with ChatGPT". No logo (no official asset with clear permission found).
- Do not show the plan name (Plus/Pro).
- Check plan eligibility at sign-in (surface the 403 `subscription_sharing_user_not_eligible` state in Settings
  instead of waiting for the first take).
- Model: the first model `GET /v1/models` lists with `visibility == "list"`; no model picker.
- Plan limit reached (429): main window offers "Manage usage" (https://chatgpt.com/settings/usage) **and**
  "Use an API key" (opens Settings on the API key row). No reset time shown.
- Signed in but plan usage off: main window says "Turn on plan usage in Settings" instead of the "Add an AI
  key" line.
- Sign out deletes the tokens on this PC only; a disconnect on chatgpt.com shows "ChatGPT signed you out" on the
  next take. Accepted.
- Loopback callback `http://127.0.0.1:1455/auth/callback`, falling back to any free port if 1455 is taken.
- Real OAuth and inference per `research.md`: dynamic registration (`client_id=dynamic_agent_client`, save the
  issued `oaiapp_...` id), PKCE S256, scopes incl. `chatgpt.tokens.use.direct` checked before any call,
  Responses API with `store:false`, `stream:true`, success only on `response.completed`. Tokens stored
  encrypted per Windows user like the API key. Never reuse the Codex client id.
- Base SHA unchanged at approval: 73fa6c85536209e014d281508c3c6edd44a70a33cf7248d93fdae51cbc66f0c2.
- Commit the prototype folder (brief, README, research, patch, screens-chosen) with the feature; not the
  other variants' screens.

### Implementation choices and fixes (2026-12-21)

- 503 `usage_unavailable` shows as Failed ("Try again"), no automatic backoff. Models list fetched per take.
  `ext_agent_host_id` not sent (devkit default).
- Fixed along the way: `ApiKeyProtector.Unprotect` crashed on a non-base64 saved value; now reads as no key.
- Fixed along the way (test round 1): a failed or declined "Turn on plan usage" keeps the signed-in account
  visible with the error line next to it, and keeps a pending sign-out's Undo; a refresh that comes back
  without `chatgpt.tokens.use.direct` turns `ChatGptPlanUsage` off (this is how the main window's "Turn on
  plan usage" state is reached, since Save stays blocked with plan usage off); token records never print
  tokens in `ToString`; a JWK missing `n`/`e` fails cleanly.
