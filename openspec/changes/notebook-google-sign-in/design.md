# Design

## Context

See proposal.md for the motivation. The app reads the notebook list with `notebook_list` through `POST {proxy}/mcp-rest/tools/call` (`NotebookClient`). `NotebookCatalog` keeps the titles and an `UnavailableReason`. The view model shows that reason as `NotebooksStatus`. An expired login comes back as `status: "error"` with « Authentication expired. Run 'nlm login' … ». The proxy's `notebooklm` server (notebooklm-mcp-cli 0.16.10) runs on the proxy host and has `save_auth_tokens(cookies: str, …)`. Today the app's key may not call it (403 « not allowed … Contact proxy admin »). On this PC, `nlm` (the same package) keeps its login in `%USERPROFILE%\.notebooklm-mcp-cli\profiles\<profile>\cookies.json`, a list of browser cookies, and `nlm login` drives Chrome through its own profile until NotebookLM is reachable.

## Goals / Non-Goals

**Goals:**
- A user who is not technical can repair notebook access from the window.
- The same path for the button and an agent. Secrets stay out of logs, events and results.

**Non-Goals:**
- Changing the proxy's configuration (the admin allows `save_auth_tokens` outside this repo).
- Signing in on a PC without `nlm`. The app reports it and gives the install command, but does not install it.
- Copying cookies out of the user's everyday Chrome profile.

## Decisions

### D1 Expired login is a distinct catalog state
`NotebookListResult` gains a failure kind. A failure text that contains « Authentication expired » or « nlm login » (case ignored) is `AuthExpired`, and everything else keeps the current behavior. The catalog exposes `AuthExpired`, and its reason reads « connexion Google expirée ». Matching on text is fragile, but the server gives no code. Tests pin the current message, and an unrecognised text only means no banner, so nothing worse happens.

### D2 Sign-in runs `nlm login` as a child process
`NotebookSignIn` (App) finds `nlm` on PATH, then `%USERPROFILE%\.local\bin\nlm.exe`, and runs `nlm login` without a console window. It waits at most 5 min, and stopping (window closed, timeout, app quitting) kills the process tree. Exit code 0 means signed in. A non-zero exit or a kill means cancelled or timed out. Reusing the tool keeps Google's sign-in in a real browser. Embedding a WebView sign-in was rejected because Google blocks embedded sign-ins.

### D3 Cookies converted and pushed with `save_auth_tokens`
After a successful login, the app reads the profile's `cookies.json` (default profile, or `nlm`'s configured default). It keeps cookies whose domain ends with `google.com`, joins them as a `name=value; …` Cookie header, and calls `save_auth_tokens` with `cookies` only. The server derives the CSRF token and session itself. The call goes through `NotebookClient` with the app's key and `X-Assistant-Name`, so the tool name is not a new route. A 403 « not allowed » becomes `proxy_refused`. The values exist only in memory for that call and never reach logs, events or the state.

### D4 Re-list, then report
After the push, the catalog is refreshed. `restored` means the list now holds notebooks. A failure kind still `AuthExpired` means `failed`, with the server's text minus secrets.

### D5 Prompt and banner
The banner binds to `NotebooksAuth` (`ok`, `expired`, `signing_in`) and to the last outcome message. « Plus tard » hides it until restart, and the state is not remembered, so the setting needs no `set_options` option. The spoken line is the notebook answer's « not found / unavailable » path. When a notebook question arrives while the login is expired, the assistant says one fixed French line once per session instead of failing silently, and then answers as it does today without a notebook.

### D6 Control
`google_sign_in(confirm)` maps to the same `SignInToGoogleAsync` as the button, and a running sign-in is joined. `get_state` gets `notebooksAuth`. The events are `notebooks_auth_expired` (once per change to expired), `notebooks_sign_in_started` and `notebooks_sign_in_ended` (`outcome`). `ControlCoverage`: `SignInToGoogleCommand` → `google_sign_in`, and `DismissSignInCommand` is exempt because it only hides the banner.

## Risks / Trade-offs

- [The error text changes in a future notebooklm-mcp-cli] → The match covers two phrases, a test pins them, and the fallback is today's behavior.
- [`save_auth_tokens` not allowed on the proxy] → An explicit `proxy_refused` message names the fix. The local login is still renewed.
- [Cookies in transit] → They travel only to the user's own proxy, over the same channel as the app's key. They are never logged, and the string is cleared after the call.
- [`nlm login` needs an interactive desktop] → The app runs only on the user's desktop. An agent call still opens the browser for the user there.

## Migration Plan

No data migration. Deploy the app, then allow `save_auth_tokens` for the app's key on the proxy. Until then, sign-in reports `proxy_refused`. To roll back, revert the change. Nothing persistent is written by the app.
