# Proposal

## Why

The LiteLLM proxy now offers the NotebookLM tools `notebook_list` and `notebook_ask` on the same `/mcp-rest` call,
key and `X-Assistant-Name` the app already uses. The user wants to ask out loud « Qu'est-ce que dit mon carnet sur la
gestion de projet à propos des risques ? » and hear an answer drawn from that notebook's sources. A NotebookLM answer
takes 25 to 30 s or more, so the wait has to be announced, bounded and stoppable, and the answer said in speech, not
read out as markdown with citations. Also, when the model creates a notebook during a conversation (the proxy runs
its NotebookLM tools), the user sees nothing today and has to look for it in NotebookLM.

## What Changes

- With relay on, Gemma decides whether a question is about the user's notebooks, just as it decides a web search. It
  gets the current notebook titles (`notebook_list`, cached a few minutes; no title is ever hard-coded) and picks one
  notebook, says the question is about the notebooks but names none that fits, says a named notebook does not exist,
  or says no. A general question never goes to NotebookLM: only a question that refers to the notebooks (« carnet »,
  « notebook », « mes notes ») or names one of them does.
- When a notebook is chosen, the assistant at once says a configurable line (« Je regarde dans ton carnet « … ». »),
  then asks `notebook_ask` with a standalone version of the question and that notebook. Past a threshold it says a
  wait line, repeated at a set interval, like `BROWSE_WAIT_TEXT`.
- The relay model (`CONTINUE_MODEL`) rewrites NotebookLM's `answer` for speech. Citation marks such as `[1, 2]` and
  markdown are never spoken. The answer's card shows « 📓 Carnet : <titre> » and the sources NotebookLM cites, kept in
  the history entry.
- No notebook fits: the assistant asks « Dans quel carnet ? » and names the notebooks. The question is kept 5 minutes,
  and a reply that names a notebook runs it. Every notebook is never asked by default.
- A named notebook that is not in the list, or a proxy reply « No single notebook matches », makes the assistant say
  so at once and name the notebooks (the proxy's `notebooks` field when it gives one).
- A time limit (`NOTEBOOK_TIMEOUT_MS`, 90 s). Arrêter, Échap or a newer question cancels the wait. Timeouts and
  failures say a short line and do not block the next question.
- A new option, « Carnets NotebookLM », on by default and remembered, shown with the relay options. It is disabled,
  with the reason, when the proxy does not answer `notebook_list`. An agent reaches it through `set_options`
  `notebooks`. `get_state` reports it and the notebooks known, and events let an agent follow the wait.
- The proxy reports each notebook it created during an answer, in the `X-NotebookLM-Created` header
  (percent-encoded UTF-8 JSON `[{id, title, url?}]`) or, for a streamed answer, in a `notebooklm_created` field of a
  final stream chunk. The answer's card in the central zone then shows « 📓 Carnet créé : <titre> ». Clicking the line
  opens the notebook in Google Chrome, or in the default browser when Chrome is not installed. The « 📓 Carnet » line
  of a notebook answer opens the same way.
- An agent opens a notebook with the new `open_notebook` tool, and follows creations through a `notebook_created`
  event.
- New `.env` variables (tool names, limits, prompts, spoken lines), documented in `.env.example`, the settings
  catalog and the README.

## Capabilities

### New Capabilities

- `notebook-answers`: answering a spoken question from the user's NotebookLM notebooks through the proxy. Covers the
  notebook decision, the wait lines, the spoken rewrite, the card lines, missing or unnamed notebooks, the time limit,
  stopping, the option and the settings. It also covers notebooks created during a conversation: showing them and
  opening them in Chrome.

### Modified Capabilities

- `local-control`: new requirements for the `notebooks` option of `set_options`, its `get_state` fields, the
  notebook events and result fields, and the `open_notebook` tool.

## Impact

- Core: a new NotebookLM client that calls the proxy's `/mcp-rest` tools, with a notebook-list cache. The
  `AnswerPipeline` gets the notebook decision (run alongside the search decision), the wait, the rewrite and new
  pipeline events. Also new prompts and texts in `DefaultPrompts`, new settings in `AppSettings`, `SettingsCatalog` and
  `SettingsHelp`, a `Notebooks` preference, and new stats fields.
- App: `MainViewModel` (the option, the « which notebook » question kept pending, card lines, history), the Réglages
  checkbox, `AssistantControlAdapter`, `ControlCoverage`.
- Control: `ControlTools.OptionNames`, the `Contracts` state, event and result fields.
- Tests: Core.Tests (decision parsing, citation stripping, wait-line order, timeout and stop, missing notebook, fake
  controller) and App.Tests (`ControlCoverageTests`).
- Created notebooks: the answer stream reads the report (in `LiteLlmClient` and the SSE reader), plus a `NotebookOpener`
  (finds Chrome, checks the host) and an `OpenNotebookCommand` in the view model.
- Docs: `.env.example`, README, and the reporting contract in `deploy/litellm/README.md`.
- Depends on the proxy's NotebookLM tools being enabled for the app's key. Without them the feature is unavailable and
  nothing else changes.
- **Proxy change outside this repo:** the proxy must emit the created-notebook report. Until it does, no « Carnet
  créé » line appears, and nothing else is affected.
