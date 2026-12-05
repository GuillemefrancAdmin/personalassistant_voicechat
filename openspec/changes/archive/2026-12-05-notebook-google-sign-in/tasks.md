# Tasks

## 1. Detecting an expired login (Core)

- [x] 1.1 Add a failure kind to `NotebookListResult` and classify « Authentication expired » / « nlm login » as `AuthExpired` (D1). Expose `AuthExpired` and the reason « connexion Google expirée » from `NotebookCatalog`. Verify: `NotebookCatalogTests` cover the current server message, another error, and recovery after a successful refresh.
- [x] 1.2 Add the cookie conversion (D3: `cookies.json` → `name=value; …` for google.com domains) and a `SaveAuthTokensAsync` call on `NotebookClient` that maps 403 « not allowed » to a refusal. Verify: tests with a fake handler check the request body names `save_auth_tokens` with only `cookies`, the 403 mapping, and that no cookie value appears in the logged text.

## 2. Sign-in in the window (App)

- [x] 2.1 Add `NotebookSignIn` (D2): find `nlm`, run `nlm login` hidden, 5-minute limit, kill on stop or quit, outcomes `restored` / `tool_missing` / `cancelled` / `timeout` / `proxy_refused` / `failed`. Verify: App tests with a fake process starter cover each outcome and the kill on timeout.
- [x] 2.2 Add `NotebooksAuth`, the banner with « Se connecter à Google » / « Plus tard » (`SignInToGoogleCommand`, `DismissSignInCommand` as `[RelayCommand]`s), progress and outcome text, and the re-list after a push (D4, D5). Verify: an App test drives the commands with fakes, and the banner shows only for an expired login.
- [x] 2.3 Say the sign-in line once per session when a notebook question arrives while the login is expired (D5). Verify: a pipeline test with two notebook questions hears the line once.
- [x] 2.4 Document the banner, the `nlm` requirement, its install command and the proxy's `save_auth_tokens` allowance in README and `deploy/litellm/README.md`. Verify: both name the tool and the outcome messages.

## 3. Control

- [x] 3.1 Add `google_sign_in(confirm)`, `get_state` `notebooksAuth`, and the events `notebooks_auth_expired`, `notebooks_sign_in_started`, `notebooks_sign_in_ended` through `IAssistantController` and `AssistantControlAdapter` on the button's path (D6). Map the commands in `ControlCoverage`. Verify: `ControlCoverageTests` pass, and `ControlTests` against `FakeController` cover the refusal without confirm, the joined call and each outcome.

## 4. Integration

- [x] 4.1 Run `dotnet build` and `dotnet test`. Verify: all pass.
- [x] 4.2 Live check through the control MCP: with the proxy's login expired, `get_state` reports `notebooksAuth: "expired"` and the banner shows (screenshot). `google_sign_in` with `confirm: true` opens Chrome. After the sign-in it returns `restored`, or `proxy_refused` until the proxy allows the tool, and `notebook_list` succeeds through the app. Check app.log has no cookie value.

Live check (2026-12-05, debug build, local stand-in proxy answering `notebook_list` « Authentication expired »): `notebooksAuth: "expired"` and the banner shown; the notebook question said the sign-in line once (« notebooks: sign-in line said »); `google_sign_in` without `confirm` refused; with `confirm: true`, `nlm login` ended in 2.8 s from the saved profile, 30 google.com cookies were sent with only `cookies`, and the real proxy answered 403 → `proxy_refused`. With the push accepted, `restored`, `notebooksAuth: "ok"`, the 9 real notebooks listed and the banner gone. None of the 56 cookie values in app.log.

## Workflow follow-up

- Commit on `main` and push (never `.env`).
- Ask the proxy admin to allow `save_auth_tokens` for the app's key.
- Archive the change after 4.2 passes.
