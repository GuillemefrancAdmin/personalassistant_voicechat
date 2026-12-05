## Why

The first real use of the notebook features (2026-12-05) showed five problems:

- « Crée un nouveau carnet NotebookLM intitulé « Test connexion Google » » was taken for a question about a notebook of that name. The assistant answered « Je ne trouve pas ce carnet », while the proxy created the notebook anyway.
- Quitting the app left `nlm login` running. Only the 5-minute limit would have stopped it.
- `nlm login` hung in its hidden console after the user had signed in in Chrome. Nothing was logged, so the cause can't be seen, and the user could only wait.
- The sign-in pushed whatever cookies were on disk without checking them. A push of stale cookies replaced the proxy's working login.
- The proxy README doesn't say which key settings the notebook features need.
- With the key opted in for chat tools, one « crée un carnet » created the notebook twice. The proxy gave the NotebookLM tool to every request of the key: the one-line decisions and the opener as well as the answer.
- **The push itself breaks the login.** The proxy's NotebookLM server keeps only the "essential" cookies of a `save_auth_tokens` push, and Google no longer accepts that set. Every push replaced the full login (30 to 57 cookies) and cut NotebookLM off, both on the proxy and in `nlm` on this PC. The server shares this PC's `~/.notebooklm-mcp-cli` folder (mounted as `/data`), so `nlm login` alone renews the proxy's login.

## What Changes

- A request to create a notebook (« crée / fais / ouvre un (nouveau) carnet… ») is never sent to the notebook-question path. It goes to the usual answer, where the proxy's tools create it. The decision prompt also says so, with an example.
- The sign-in stops `nlm` with its children when the app quits.
- A new « Annuler » button and `google_sign_in` with `cancel: true` stop a running sign-in. The outcome is `cancelled`.
- `nlm` runs with stdin closed and its output read. Its last lines go to app.log (they contain no cookie values) and to the `failed` message.
- **BREAKING (sign-in):** the sign-in no longer pushes anything. It is `nlm login`, then `nlm login --check`, then the notebook list read again through the proxy. When the check fails, the outcome is the new `invalid`. When the proxy still says the login expired after a valid local login, the outcome is the new `not_shared`: the proxy doesn't use this PC's login folder. `proxy_refused`, `save_auth_tokens`, the cookie conversion and `SaveAuthTokensAsync` are removed.
- Proxy (outside this repo): `save_auth_tokens` is taken out of `allowed_tools` again and the key's `notebooklm_auth` flag is dropped. The callback's guard stays in case the tool is re-added. `NOTEBOOKLM_TOOL_MODELS` (`relay-gemma-26b,reasoning-fast`) limits the chat tool to the answer models.
- `deploy/litellm/README.md` documents the app key's settings (`metadata.notebooklm`, `object_permission.mcp_servers`), `NOTEBOOKLM_TOOL_MODELS`, the shared login folder, and why `save_auth_tokens` stays refused.

## Capabilities

### New Capabilities

### Modified Capabilities
- `notebook-answers`: creation requests bypass the notebook decision. The sign-in renews this PC's login and no longer pushes it; it can be cancelled and stops on quit.
- `local-control`: `google_sign_in` accepts `cancel: true`; its outcomes lose `proxy_refused` and gain `invalid` and `not_shared`.

## Impact

- Core: `NotebookRequests.IsCreate`, the notebook decision in `AnswerPipeline`, `DefaultPrompts.NotebookDecide`, `SignInOutcome` (`invalid`, `not_shared`, no `proxy_refused`); `NotebookAuth.CookieHeader`, `NotebookClient.SaveAuthTokensAsync` and `SaveTokensResult` removed.
- App: `NotebookSignIn` (no push, check step, stdin and output, cancellation), `MainViewModel.SignIn` (cancellation on quit, `CancelSignInCommand`), the banner's « Annuler ».
- Control: `google_sign_in(cancel)`, `IAssistantController.CancelGoogleSignIn`, `ControlCoverage`.
- Docs: README and `deploy/litellm/README.md`.
