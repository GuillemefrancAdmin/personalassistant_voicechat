# Proposal

## Why

When the proxy's NotebookLM login expires, notebook answers stop and the only trace is a status in a tooltip (« Authentication expired. Run 'nlm login' »). The user has to know that `nlm login` must run, and where. The app should ask for a Google sign-in itself and repair the proxy's login.

## What Changes

- Recognise an expired NotebookLM login in the notebook list's failure, separately from other failures.
- When it is expired and « Carnets NotebookLM » is on, show a banner « Connexion Google requise pour tes carnets » with « Se connecter à Google » and « Plus tard ». Say it aloud once per session, the first time a question needs a notebook.
- « Se connecter à Google » runs `nlm login` on this PC, which opens Chrome on Google's sign-in. Then it sends the new NotebookLM cookies to the proxy's `notebooklm` server with its `save_auth_tokens` tool, through LiteLLM's `/mcp-rest` route with the app's key, and reads the notebook list again.
- Report each failure plainly: `nlm` missing (with the install command), sign-in cancelled or timed out, proxy refusing `save_auth_tokens` (the tool must be allowed for the app's key), or the list still failing.
- Add a `google_sign_in` control tool (`confirm: true`), `get_state` fields and events, on the same path as the button.

## Capabilities

### New Capabilities

- None.

### Modified Capabilities

- `notebook-answers`: Detect an expired NotebookLM login, ask the user to sign in, and restore the proxy's login.
- `local-control`: Let an agent start the sign-in and follow its state.

## Impact

- Core: notebook list failure classification, cookie conversion, the `save_auth_tokens` call through the existing notebook client.
- App: banner and commands in the view model, running `nlm login` as a child process, re-listing notebooks, spoken prompt.
- Control: new tool, state fields and events, `ControlCoverage`, tests, README.
- Outside this repo: the proxy admin must add `save_auth_tokens` to the `notebooklm` server's allowed tools for the app's key. `nlm` (notebooklm-mcp-cli) must be installed on the PC that signs in.
