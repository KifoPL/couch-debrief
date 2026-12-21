# Sign in with ChatGPT: what OpenAI documents (checked 2026-12-21)

Issue #23. Background on other providers in #20. This file holds facts for the agents; it is not a decision.

## The blocker in #23 is gone

#23 said "nothing to build until a client id is granted". That is no longer true for open-source apps.
OpenAI's open-source path registers the client dynamically on the user's first sign-in, with no form,
no client secret and no API key. ChatGPT plan usage is available "to open-source projects, personal projects
that run locally, and selected private apps". Couch Debrief is both open source and local.

Never reuse the Codex CLI client id or tokens.

Sources:
- https://developers.openai.com/cookbook/articles/sign-in-with-chatgpt
- https://developers.openai.com/siwc/token-sharing-open-source
- https://developers.openai.com/siwc/token-sharing-open-source/sign-in
- https://developers.openai.com/siwc/token-sharing-open-source/models-and-inference
- https://developers.openai.com/siwc/token-sharing-open-source/errors-and-recovery
- https://help.openai.com/en/articles/20001410-sign-in-with-chatgpt
- Reference devkit (TypeScript): https://github.com/openai/sign-in-with-chatgpt-devkit (no .NET SDK)

## Sign-in flow (public client, PKCE, loopback)

1. Start a loopback listener on `http://127.0.0.1:<port>/auth/callback` (e.g. 1455) **before** opening the
   browser. Only the port may vary between sign-ins; never `localhost`; no custom URI schemes.
2. Open the system browser at `https://auth.openai.com/api/accounts/authorize` with (URL-encoded):
   - `response_type=code`, `redirect_uri`, `state`, `nonce`, `code_challenge` + `code_challenge_method=S256`
     (fresh verifier/state/nonce per attempt)
   - `client_id=dynamic_agent_client` on first registration for an account; afterwards the saved issued id
   - `agent_name_hint=Couch Debrief` (first registration only, same name across installs)
   - `ext_agent_host_id`: stable per install (`urn:uuid:<guid>` is fine)
   - `scope=openid profile email offline_access resource.invoke chatgpt.tokens.use.direct`
   - `resource=https://api.openai.com/v1`
   - optional `login_hint`, `prompt=consent`
3. Callback returns `code`, `state` and, on first registration, the issued `client_id` (`oaiapp_...`).
   Validate `state`. If a new registration returns no issued id, registration is incomplete.
   Save the issued id per ChatGPT account and reuse it. Never save `dynamic_agent_client` as the id.
4. Exchange: form-encoded POST `https://auth.openai.com/api/accounts/oauth/token` with
   `grant_type=authorization_code`, issued `client_id`, `code`, `code_verifier`, same `redirect_uri`,
   same `resource`. No secret. `invalid_grant` → discard the code, start a fresh authorization.
5. Response: `id_token`, `access_token`, `refresh_token`, `expires_in` (3600), `scope`/`scopes`.
   Validate the ID token (issuer `https://auth.openai.com`, audience = issued client id, expiry, nonce);
   use `sub` as identity and `email` for display.
6. **Plan usage only if granted scopes include `chatgpt.tokens.use.direct`.** A valid ID token alone does not
   authorize plan usage. If declined or missing: keep the sign-in, mark plan usage off, and offer to enable it
   (re-run with `prompt=consent`) or use an API key instead.
7. Refresh with `grant_type=refresh_token` at the same token endpoint (standard OAuth; exact params not
   spelled out on the pages read: verify against the devkit source). Refresh errors `invalid_grant`,
   `invalid_refresh_token`, `token_expired`, `refresh_token_expired`, `refresh_token_invalidated`,
   `refresh_token_reused` → clear tokens and sign in again with the saved issued client id.
   `invalid_client` → configuration problem.
8. Tokens are secrets: never log them, store them protected (the app already encrypts the API key per Windows
   user, see `ApiKeyProtector.cs`). OpenAI does not notify the app when the user disconnects it.

## Model calls

- `POST https://api.openai.com/v1/responses` (Responses API, **not** `/chat/completions`, not ChatGPT
  `backend-api`), headers `Authorization: Bearer <access_token>`, `Content-Type: application/json`.
- Body: `model`, `input` (array of `{role, content}` messages), `store: false` (required), `stream: true`
  (required). Treat success only on the `response.completed` event; a stream that ends without it is a failure;
  handle `response.incomplete` separately.
- Models: `GET https://api.openai.com/v1/models`, keep `visibility == "list"`, use `slug` as model and
  `display_name` in the UI; refresh when the account changes. No fixed model list is documented.
- Errors (keep status, `error.code`, `error.param`, request id):
  - `subscription_sharing_usage_limit_exceeded` (429): stop plan-funded calls, link "Manage usage" to
    https://chatgpt.com/settings/usage. Do not guess a reset time.
  - `subscription_sharing_user_not_eligible` (403): the plan cannot be used (e.g. free account).
  - `subscription_sharing_usage_unavailable` / `subscription_sharing_user_unavailable` (503): retry with bounded backoff.
  - `subscription_sharing_unsupported_capability` (400, see `error.param`).
  - `subscription_sharing_invalid_user` (401), `chatpass_v2_*` (403): sign in again.
  - Before the stream opens: `{"detail": "..."}` with 401/403/503.
  - OpenAI never silently switches billing; offer the user's API key as the fallback.

## Branding

- Button label "Continue with ChatGPT" or "Sign in with ChatGPT"; compact form may use the ChatGPT logo with
  "ChatGPT". Approved OpenAI branding only; same prominence as other sign-in options.
- A "Manage usage" link to https://chatgpt.com/settings/usage.
