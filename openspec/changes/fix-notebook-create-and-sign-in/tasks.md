# Tasks

## 1. Creation requests (Core)

- [x] 1.1 Add `NotebookRequests.IsCreate` (D1) and skip the notebook decision when it matches. Add the rule and an example to `DefaultPrompts.NotebookDecide`. Verify: Core tests cover « Crée un nouveau carnet NotebookLM intitulé « Test connexion Google ». », « Fais-moi un notebook sur les abeilles », and questions about a notebook that must not match. A pipeline test shows that a creation request never reaches the notebook path.

## 2. Sign-in hardening (App)

- [x] 2.1 `NotebookSignIn`: stdin closed, output read into a ring and logged, `PYTHONIOENCODING=utf-8` (D3), then `nlm login --check`, with the new outcome `invalid`. Verify: App tests with fakes for an invalid check, a valid check, and a real-process test showing that a script waiting for input exits at once.
- [x] 2.1b Remove the push (D4): no `save_auth_tokens`, `NotebookAuth.CookieHeader`, `NotebookClient.SaveAuthTokensAsync` or `SaveTokensResult`, no `proxy_refused`. After a valid check the view model reads the list again: available means `restored`, still expired means `not_shared`. Verify: App tests for `restored` and `not_shared` through `TestWindow`'s fake proxy, and no request names `save_auth_tokens`.
- [x] 2.2 Cancellation (D2): a sign-in `CancellationTokenSource`, `CancelSignInCommand` and « Annuler » in the banner while signing in, cancelled on app shutdown. Verify: an App test cancels a running fake sign-in and gets `cancelled`, and shutdown cancels it.

## 3. Control

- [x] 3.1 `google_sign_in(cancel)` through `IAssistantController.CancelGoogleSignInAsync`, the `invalid` / `not_shared` / `none_running` outcomes (no `proxy_refused`), and `CancelSignInCommand` in `ControlCoverage` (D5). Verify: `ControlCoverageTests`, and `ControlTests` with `FakeController` for cancel while running and with none running.

## 4. Docs and checks

- [x] 4.1 README (banner « Annuler », no push, `invalid`, `not_shared`, `cancel`) and `deploy/litellm/README.md` (the key's `metadata.notebooklm` and `object_permission.mcp_servers`, `NOTEBOOKLM_TOOL_MODELS`, the shared `/data` folder, why `save_auth_tokens` stays refused). Verify: both name them, and neither tells anyone to allow `save_auth_tokens`.
- [x] 4.2 `dotnet build` and `dotnet test`. Verify: all pass.
- [x] 4.3 Live check with the debug build and the real proxy: « Crée un nouveau carnet NotebookLM intitulé « Test création 3 ». » creates exactly one and the answer says so. A real `google_sign_in` returns `restored` and the proxy still lists the notebooks afterwards. A sign-in with a stand-in `nlm` that hangs is stopped by `cancel: true` and by quitting (no `nlm` left). app.log shows the `nlm` lines and no cookie value.

Live check (2026-12-05, debug build, real proxy):
- « Crée un nouveau carnet NotebookLM intitulé « Test création 3 ». » created one notebook, and the answer said so (`notebookCreateRequest: true`). Before `NOTEBOOKLM_TOOL_MODELS`, « Test création 2 » was created twice.
- A real `google_sign_in` returned `restored` in 4.1 s. The proxy still listed the 13 notebooks 20 s later, `cookies.json` kept its 57 cookies, and no `save_auth_tokens` call was made.
- With a stand-in `nlm` that never ends: `cancel: true` gave `cancelled` in 0.1 s and left no process. A sign-in followed by `quit` left no process, and app.log has the `nlm` lines.
- None of the 57 cookie values is in app.log.
