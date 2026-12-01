# Tasks

## 1. NotebookLM client and notebook list

- [x] 1.1 Call the live proxy once (`POST /mcp-rest/tools/call` with `notebook_list`, then `notebook_ask` on one notebook and on an unknown title) with the app's key. Record the exact tool names, the reply wrapper (direct JSON or MCP `content[].text`) and the source-title field in design.md D1/D7. Verify: the three replies are saved as test fixtures under `tests/PersonalAssistant.VoiceChat.Core.Tests/Fixtures/notebooks/`.
- [x] 1.2 Add `Core/Notebooks/NotebookClient.cs` (D1): list and ask, with the bearer key and `X-Assistant-Name`, both reply shapes parsed, outcomes `success` / `not_found` / `timeout` / `error`, and no throw except on caller cancellation. Verify: new `NotebookClientTests` pass against the fixtures and a fake handler (success, not-found with `notebooks`, HTTP 500, invalid JSON, timeout, cancellation).
- [x] 1.3 Add `NotebookCatalog` (D2): warm-up fill, `NOTEBOOK_LIST_CACHE_S` expiry, stale-while-refresh, the old list kept on failure, and the unavailable reason. Verify: tests with a fake `TimeProvider` show a renamed notebook offered after expiry, one refresh at a time, and the old list kept on a failed refresh.
- [x] 1.4 Add the settings (`NOTEBOOK_*` from the spec) to `AppSettings`, `SettingsCatalog` and `SettingsHelp`, and the prompts and texts to `DefaultPrompts`. Document every variable in `.env.example`. Verify: a `ConfigurationTests` case reports an invalid `NOTEBOOK_TIMEOUT_MS` naming the variable and uses 90000, and the server settings tests list the new keys.

## 2. Decision and cleaning

- [x] 2.1 Write `NOTEBOOK_DECIDE_PROMPT` and the `NotebookReplies.Parse` line parser (`NON`, `CARNET <n> : …`, `CARNET ?`, `CARNET INCONNU`, plus noise and an out-of-range `<n>`) (D3). Verify: parser tests cover each form, and an out-of-range number counts as `NON`.
- [x] 2.2 Add `NotebookText.Clean` and the streaming citation stripper (D5). Verify: tests show `[1]`, `[1, 2]`, `[3-5]`, `【1】`, `¹`, headings, bullets, `**bold**`, tables and `[texte](url)` removed or reduced to their text, and a citation split across two stream chunks is still removed.

## 3. Pipeline

- [x] 3.1 Add `AnswerRequest.Notebooks` and `PendingNotebook`. Run the notebook decision alongside the search decision when offered (spec: availability), and let a notebook pick win over a search with no speculation. Verify: `NotebookPipelineTests` with a fake model show no notebook call for « Comment volent les avions ? » and « C'est quoi la gestion des risques en projet ? », and that a pick suppresses the search and speculation.
- [x] 3.2 Add the notebook path (D4): the start line as `fixedText`, the ask under the timeout CTS, wait lines at the after/repeat delays, the relay rewrite from the cleaned answer between `<<<CARNET>>>` markers, and the new pipeline events. Verify: tests with a fake `TimeProvider` show the start line yielded before the ask completes, wait lines at 15 s and 45 s for a 50 s ask, none for 10 s, and no `[n]` in any `TextDelta` or in the relay payload.
- [x] 3.3 Add the « which notebook » and « not found » paths with the kept question (D6), from Gemma's `CARNET ?` / `INCONNU` and from the proxy's `notebooks` error. Verify: tests show the which/not-found lines name every title with no ask call (or right after the proxy's error), a reply naming a notebook runs the kept question, and any other reply goes on as a new question.
- [x] 3.4 Handle timeout, stop and failure: the timeout or failed line, nothing after a stop, stats fields (spec: stats). Verify: tests show the timeout line and `notebook_error` = timeout, cancellation mid-wait ending the stream with no more deltas and `stopped`, and the next request on the same pipeline answering normally.

## 4. App, option and control

- [x] 4.1 Add `UserPreferences.Notebooks` (default on), `MainViewModel.Notebooks`, the Réglages checkbox under the relay options (hidden without relay, disabled with the reason when unavailable), catalog warm-up at startup, and `AnswerRequest.Notebooks` wiring. Verify: the app shows the checkbox and it is remembered after a restart.
- [x] 4.2 Turn the pipeline events into « 📓 Carnet : … » and « 📄 Source : … » card lines (never spoken), saved on the history entry and shown again when a conversation is reopened, with the kept question held like `_pendingSearch`. Verify: a `HistoryTests` case round-trips the notebook and sources.
- [x] 4.3 Add `notebooks` to `ControlTools.OptionNames` and `set_options`, `IAssistantController` and `AssistantControlAdapter` (same path as the checkbox), and the `get_state` fields `notebooks`, `notebooks_available`, `notebooks_unavailable_reason` and `notebook_titles`. Add the events `notebook_started`, `notebook_wait`, `notebook_asked_which`, `notebook_not_found` and `notebook_failed` to the `get_events` description, and the notebook and sources to the waited result. Add `["Notebooks"] = new Option("notebooks")` to `ControlCoverage`. Verify: `ControlCoverageTests` pass, and `ControlTests` against `FakeController` cover setting `notebooks` and reading the new state fields.
- [x] 4.4 Document the feature in README (when it triggers, the option, the wait, the settings). Verify: README names every `NOTEBOOK_*` variable that `.env.example` lists.

## 5. Created notebooks

- [x] 5.1 Document the created-notebook report (D9: `X-NotebookLM-Created` header, `notebooklm_created` stream field, JSON shape, percent-encoding, why streamed answers need the field) in `deploy/litellm/README.md`, next to the Mem0 headers, and mention it in README. This is the contract the proxy change (outside this repo) must follow. Verify: both READMEs describe the same fields.
- [x] 5.2 Read the report from the response header and from stream chunks in the SSE reader, and emit `NotebookCreated` events from every answer stream, matched by id, with the catalog cleared. Verify: `LlmTests` cases parse a header, a final chunk, both at once (one event), percent-encoded accents, and a malformed report (logged and skipped, answer intact).
- [x] 5.3 Show each created notebook as a clickable « 📓 Carnet créé : <titre> » line on the answer's card in the central zone (never spoken). Save it with id and address on the history entry, and make the « 📓 Carnet » line of notebook answers clickable too. Verify: a `HistoryTests` case round-trips a created notebook, and the line shows again after reopening the conversation.
- [x] 5.4 Add `NotebookOpener` (D10: the address check, Chrome from App Paths or Program Files, default-browser fallback) and `OpenNotebookCommand` bound on the lines. Verify: tests show a foreign `url` replaced by `https://notebooklm.google.com/notebook/<id>`, the Chrome path used when found and the shell fallback otherwise (with a fake process starter), and nothing started for a blank id.
- [x] 5.5 Add the `open_notebook` tool (id or title, error listing titles when unknown) through `IAssistantController` and `AssistantControlAdapter` to the same command. Add the `notebook_created` event and created notebooks in the waited result, and map `OpenNotebookCommand` to `open_notebook` in `ControlCoverage`. Verify: `ControlCoverageTests` pass, and `ControlTests` against `FakeController` cover `open_notebook` by id, by title and unknown.

## 6. Integration checks

- [x] 6.1 Run `dotnet build` and `dotnet test` for the solution. Verify: all tests pass.
- [x] 6.2 Live check through the control MCP on the running app. Run `set_options notebooks` off and on and check `get_state`. Send `ask_text` with wait for « Qu'est-ce que dit mon carnet sur la gestion de projet à propos des risques ? »: expect `notebook_started`, `notebook_wait` if over 15 s, a spoken answer with no `[n]` in `answer_text`, and the notebook and sources in the result. Send « Comment volent les avions ? »: expect no notebook event. Send an unknown notebook: expect `notebook_not_found` with the titles. Call `stop` during a wait: expect `notebook_failed` `stopped`, then a normal next answer. Check app.log.
- [ ] 6.3 Live check of created notebooks, once the proxy emits the report: `ask_text` with wait « Crée un carnet pour mon plan de rénovation ». Verify: a `notebook_created` event, the « 📓 Carnet créé » line on the card (screenshot), and `open_notebook` with that title opening the notebook in Chrome.
- [ ] 6.4 Real spoken test: the user asks one of their notebooks out loud. Verify: the start line is heard at once, a wait line if long, a natural spoken answer with no citation numbers, and the card shows the notebook and sources. Then the user clicks a « 📓 Carnet créé » line in the window and Chrome opens that notebook.

## Workflow follow-up

- Commit on `main` and push to origin (never `.env`).
- Archive the change with `openspec archive answer-from-notebooks` once the spoken test passes.
