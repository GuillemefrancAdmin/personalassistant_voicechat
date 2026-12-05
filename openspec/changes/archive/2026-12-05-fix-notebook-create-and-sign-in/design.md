## Context

The first live use of `notebook-google-sign-in` and of notebook creation, on 2026-12-05, found the problems listed in the proposal.

## Decisions

**D1. Creation requests skip the notebook decision, in code.** `NotebookRequests.IsCreate(question)` matches, without accents or case: a creation verb (crée, créer, créez, fais, faire, ouvre, ouvrir, démarre, commence, nouveau/nouvel) followed by « carnet » or « notebook » within a few words (« crée-moi un nouveau carnet sur… », « fais un notebook… »). When it matches, the decision is `None` and Gemma is not called. A code check is used because a user-overridden `NOTEBOOK_DECIDE_PROMPT` would lose a prompt-only fix. The default prompt also gets a rule (« asking to create a notebook is NON ») and an example, for wordings the check misses.

**D2. Cancellation token.** `MainViewModel` keeps a `CancellationTokenSource` for the sign-in. It is cancelled by « Annuler », by `google_sign_in(cancel: true)`, and by the app's shutdown. That shutdown is the same place that already stops the other background work; if there isn't one, it hooks `Application.Exit` through the view-model's dispose path. `RunAsync` already kills the process tree when the token fires. A cancelled sign-in ends with `cancelled`.

**D3. Hidden console without traps.** `RedirectStandardInput = true`, and stdin is closed right after the start, so a prompt reads EOF and `nlm` exits instead of waiting. stdout and stderr are redirected and read asynchronously into a 40-line ring. On exit or kill, the ring is written to app.log as `notebooks: nlm …` lines. `nlm` prints the account email and status, never cookie values. The last line goes into the `failed` / `cancelled` / `timeout` message when it explains something. `PYTHONIOENCODING=utf-8` keeps « ✓ » from crashing a redirected console.

**D4. No push: renew the shared login.** `notebook-google-sign-in` pushed the cookies with `save_auth_tokens`. That server tool keeps only the "essential" cookies (`mcp/tools/auth.py`, « Filter to only essential cookies »), and Google rejects that reduced set: each push replaced the profile's full login and cut NotebookLM off, both on the proxy and in `nlm` on this PC. The proxy's `notebooklm-mcp` container mounts this PC's `~/.notebooklm-mcp-cli` as `/data` and reads the profile on every call, so `nlm login` renews the proxy's login directly (checked 2026-12-05: 13 notebooks listed again, no restart). The sign-in becomes: `nlm login` (5 min), `nlm login --check` (exit 0 means valid, 2 means invalid; 30 s), then the catalog read again through the proxy.
- The check fails: `invalid` (« La connexion Google sur ce PC n'est pas valide (…) »).
- The check passes and the proxy lists the notebooks: `restored`.
- The check passes but the proxy still says expired: `not_shared` (« … le proxy ne voit pas cette connexion : son serveur notebooklm doit utiliser le dossier ~/.notebooklm-mcp-cli de ce PC »).
- A remote proxy can't be repaired from the app. Its admin runs `nlm login` there; the banner says so through `not_shared`.

**D4b. Answer models only.** `notebooklm_tools_callback.py` gives the chat tool only to the models in `NOTEBOOKLM_TOOL_MODELS` (`relay-gemma-26b,reasoning-fast`; empty means all, as before). The app's decisions and Gemma's opener use `gemma-audio`, so only the relay answer can create.

**D5. Control.** `google_sign_in` outcomes: `restored`, `tool_missing`, `cancelled`, `timeout`, `invalid`, `not_shared`, `failed` (`proxy_refused` removed). It gets `cancel: bool`. With `cancel: true` it needs no `confirm` (it opens nothing), stops a running sign-in, and returns `cancelled`. With none running it returns `none_running`. Coverage maps `CancelSignInCommand` to that tool.

## Risks / Trade-offs

- The creation check could catch a question like « Que dit mon carnet sur l'ouverture d'un nouveau carnet ? ». To limit that, the verb must come before « carnet », within 4 words, and the question must not contain « mon carnet » / « mes carnets » before the verb. A miss falls back to the prompt rule.
- Closing stdin could make an `nlm` version that needs an answer fail. That shows up as `cancelled` with its last line, which is better than a silent 5-minute wait.
