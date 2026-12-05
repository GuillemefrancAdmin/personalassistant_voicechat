# Design

## Context

See proposal.md for the motivation. The relay path in `AnswerPipeline` already has the model to copy:

- `DecideSearchAsync` asks Gemma for one line (`NON`, a query, or `SITE …`) before the opener.
- `fixedText` replaces Gemma's opener with a set line (`SearchAutoText`, `BrowseOpenText`) and turns off speculation.
- `PendingSearch` keeps a proposed search for 5 minutes, waiting for a reply.
- Browsing says `BROWSE_WAIT_TEXT` after 3 s through a `Task.Delay` raced against the work, appending a sentence that
  ends with a space so it is spoken at once.
- Pipeline events (`SearchStarted`, `PageVisited`) become card lines in `MainViewModel` and control events through
  `Report(...)`.

The app has no `/mcp-rest` client yet. All LiteLLM traffic goes through the `llmHttp` client in `App.xaml.cs` (300 s
timeout, proxy key, `X-Assistant-Name` since the previous change). A proxy memory rule says everything goes through
LiteLLM, with no direct service addresses.

## Goals / Non-Goals

**Goals:**
- Add no latency to questions that are not about notebooks, beyond what the web search decision already costs.
- Keep the notebook path self-contained: a failure falls back to a short spoken line, never to a stuck answer.

**Non-Goals:**
- Asking every notebook when none is named (the user chose: Gemma picks, otherwise ask).
- Creating, editing or adding sources to notebooks by voice.
- A conversation thread inside NotebookLM: each call stands alone.
- Answers without relay (Gemma alone cannot rewrite a long answer well enough, and the wait line needs the relay
  turn structure).

## Decisions

**D1. A `NotebookClient` over `POST {proxy root}/mcp-rest/tools/call`.** Checked live on 2026-12-01: the route is at
the proxy root (`LITELLM_BASE_URL` without `/v1`), and the body must name the server:
`{"server_id": "notebooklm", "name": <tool>, "arguments": {...}}` (`NOTEBOOK_SERVER`, default `notebooklm`; the server
name works as well as its hash). The reply is `{"content": [{"type": "text", "text": "<tool JSON>"}],
"structuredContent": <tool JSON>}`; `structuredContent` is read first, else `content[0].text`. A not-found
`notebook_ask` answers in 0.3 s; a real one took 33 s. Requests go with the same bearer key and `X-Assistant-Name` as chat requests. Tool names come from `NOTEBOOK_LIST_TOOL` /
`NOTEBOOK_ASK_TOOL` (defaults `notebook_list` / `notebook_ask`) so a server prefix the proxy adds can be set without
code. The reply is read either as the tool's JSON object directly or as MCP `content[].text` holding that JSON. Both
are accepted because LiteLLM's REST wrapper returns the MCP content list. Like `WebSearchClient`, it never throws
except on caller cancellation: it returns an outcome with `Status` (`success`, `not_found`, `timeout`, `error`),
`Notebook`, `Answer`, `Sources` and `Notebooks`.
*Alternative:* giving the relay model `notebook_ask` as a tool and letting it call it. Rejected: the model would
decide late (after the opener), the wait could not be announced first, and the spec needs a deterministic start line.

**D2. Notebook list cache with stale-while-refresh.** A `NotebookCatalog` holds the titles and their fetch time. It is
first filled at warm-up, so the first question pays nothing. Past `NOTEBOOK_LIST_CACHE_S`, the next read returns the
old list and starts one background refresh. A failed refresh keeps the old list and logs the error. A list that never
loaded makes the feature unavailable, and its reason goes to the option's tooltip and `get_state`.

**D3. A separate Gemma decision, run in parallel with the search decision.** `NOTEBOOK_DECIDE_PROMPT` gets today's
date, the numbered titles and the recent turns (as `SearchDecisionText` does). It answers one line:
- `NON`
- `CARNET <n> : <standalone question in French>`
- `CARNET ?` (about the notebooks, none fits)
- `CARNET INCONNU` (a notebook was named that is not in the list)

Numbers instead of titles avoid spelling drift, and the app maps `<n>` back to the exact title. The prompt only says
yes when the user refers to the notebooks (« carnet », « notebook », « mes notes », « mes sources ») or names a title.
A question whose subject merely matches a title is `NON`: that is the « never by default » rule. Both decisions start
together and the pipeline awaits both, so with web search on, wall-clock time is the slower of the two (about the
same). A notebook pick wins over a search (spec: precedence).
*Alternative:* adding a `CARNET` reply to `SEARCH_DECIDE_PROMPT`. Rejected: it makes a user-overridable prompt
longer, and a custom `SEARCH_DECIDE_PROMPT` would silently lose the feature.

**D4. The notebook path reuses `fixedText`, the browse wait race, and the search continuation shape.**
- Start: `fixedText = NOTEBOOK_START_TEXT` and `notebookTask = client.AskAsync(...)` start at once. The task runs
  under a CTS linked to the answer's token, with `CancelAfter(NOTEBOOK_TIMEOUT_MS)`.
- Wait: the same `Task.WhenAny(work, delay)` loop as browsing, with a first delay of `NOTEBOOK_WAIT_AFTER_MS`, then
  `NOTEBOOK_WAIT_REPEAT_MS`. Each tick appends the wait line and emits `NotebookWaiting`.
- Answer: the relay model gets a continuation payload whose system prompt is `NOTEBOOK_ANSWER_PROMPT`, plus the
  person/date context. The user message holds the standalone question and the cleaned answer inside `<<<CARNET>>>`
  markers, as data (the same idea as `<<<PAGE>>>` in browsing). The stream goes through the existing
  `ContinuationFilter` (no repeating the start line, no end marker).
- Failure: timeout, error or not-found writes the matching fixed line as the answer's text and ends.
- Stop: the answer's token cancels the HTTP call. The pipeline ends with no further text, and the stats record
  `stopped`.

**D5. Citation and markdown cleaning in two places.** `NotebookText.Clean(answer)` removes `[n]`, `[n, m]`, `[n-m]`
(also full-width and superscript forms), headings, bullets, emphasis, tables and links (keeping their text) before the
model sees it. The streamed output also passes through the same citation stripper before `TextDelta`, so a model that
copies a mark anyway is never voiced. One pure static class is easy to test.

**D6. « Which notebook » kept as a `PendingNotebook` next to `PendingSearch`.** It holds the question, the expiry
(5 min) and the speaker. On the next question, while it is pending and the message is short (8 words at most: a
reply naming a notebook; a longer message is a new question, found in the live check), the reply goes to the notebook decision with the
kept question in the context, and Gemma picks `<n>` from the reply. `NON`, `CARNET ?` or `INCONNU` lets the reply go
on as a new question, and the pending entry is dropped. This needs no new classifier prompt. A new question also
clears it, as with `PendingSearch`.

**D7. Card lines and history.** New pipeline events: `NotebookStarted(title, question)`, `NotebookWaiting`,
`NotebookSources(titles)`, `NotebookAskedWhich(titles)`, `NotebookNotFound(titles)` and `NotebookFailed(reason)`.
`MainViewModel` turns them into « 📓 Carnet : … » / « 📄 Source : … » lines on the message, saves them on the history
entry (like the browsed pages), and reports the control events of the `local-control` delta.
Source titles: `notebook_ask` only gives source ids (`sources_used`, `references[].source_id`, `citations`). The titles
come from `notebook_get` (`sources[].{id, title, url}`, 0.5 s), called at the same moment as `notebook_ask` so it adds
no wait. The ids cited, in citation order, are mapped to titles; duplicates are dropped and the list stops at 8. A
failed `notebook_get` only means no « 📄 Source » lines.
`notebook_list` gives each notebook a `url`, but on `notebook.google.com`, not `notebooklm.google.com`; the D10 host
check therefore rebuilds the address from the id.

**D8. The option follows `WebSearch`.** It uses `UserPreferences.Notebooks = true`, a `MainViewModel.Notebooks`
observable property bound to a Réglages checkbox under the relay options, `AnswerRequest.Notebooks`, `set_options
notebooks`, `ControlCoverage ["Notebooks"] = new Option("notebooks")`, and `get_state` `notebooks`,
`notebooks_available`, `notebooks_unavailable_reason` and `notebook_titles`.

**D9. Created-notebook report: a header or a final stream chunk.** The proxy runs the model's NotebookLM tools itself,
so the app never sees a creation call. The proxy reports it, as it already does for Mem0, in one of two places:
- `X-NotebookLM-Created`: percent-encoded UTF-8 JSON `[{"id", "title", "url"?}]`. This works for non-streamed
  responses, and for streamed ones when the notebook was created before streaming began.
- A `notebooklm_created` field (same array) in a stream chunk, normally the last one before `[DONE]`.

A header alone cannot work for streamed answers. LiteLLM sends response headers
(`async_post_call_response_headers_hook`) before the first token, and a notebook created during generation is only
known afterwards. The SSE reader reads both and emits `NotebookCreated` pipeline events. The relay continuation, the
search continuation and Gemma's stream all go through it. Notebooks are matched by id, so one reported in both places
shows once. Malformed JSON, a missing id or a blank title is logged and skipped. Each report clears the
`NotebookCatalog` cache, so the new notebook is offered at once. The contract is documented in
`deploy/litellm/README.md` next to the Mem0 headers.
*Alternative:* comparing `notebook_list` after each answer. Rejected by the user in favour of an exact report: it
costs a call per answer, and it would credit a notebook made in the browser at the same moment to the answer.

**D10. Opening a notebook in Chrome.**
- `NotebookOpener` (Core, behind an interface the App implements) builds the address: the reported `url` when its host
  is `notebooklm.google.com` over https, else `https://notebooklm.google.com/notebook/<id>`.
- It finds Chrome from the `App Paths\chrome.exe` registry key (HKCU, then HKLM), then the usual Program Files paths.
  It starts Chrome with the address as its only argument, `UseShellExecute = false`, and nothing taken from the report
  other than the checked address.
- Without Chrome, it opens the address through the shell (the default browser).
- The window click is an `OpenNotebookCommand` (`[RelayCommand]`, AGENTS.md) taking the notebook's id, bound on the
  card's hyperlink.
- `open_notebook` resolves an id or title against the notebooks known: those of the current conversation's entries,
  then the catalog. It goes through `IAssistantController.OpenNotebook` to the same command.
- The « 📓 Carnet » line of a notebook answer gets the id from the catalog, by exact title.

## Risks / Trade-offs

- [The proxy does not emit the report yet] → Until it does, no « Carnet créé » line appears and nothing else changes.
  Tasks 5.1 and 6.3 note the dependency, and the live check waits for the proxy change.
- [Chrome opens a Google profile not signed in to NotebookLM] → Accepted: NotebookLM asks for sign-in. No profile
  switch is attempted.

- [The decision says yes to a general question, and a 30 s wait follows] → The prompt requires an explicit reference
  to the notebooks. Core tests cover general questions with the real default prompt through a fake model, and the live
  check asks general questions with the option on.
- [With web search off, the notebook decision adds one Gemma call (about 0.3 s) to every relay question] → It is
  logged as `notebook_decision_ms`. If it shows in the live check, add a cheap pre-filter (the question has « carnet /
  notebook / notes / sources » or a word of 5+ letters from a title) before calling Gemma. That is an implementation
  detail that does not change the spec.
- [The proxy's tool names or reply shape differ from what is assumed (server prefix, MCP content wrapper)] → Names are
  configurable and both reply shapes are parsed. Task 1.1 checks against the live proxy before coding the parser.
- [NotebookLM keeps working after Stop or a timeout] → Accepted: the app drops the reply. The proxy side is not the
  app's concern.
- [Long answers make the rewrite slow to start] → The cleaned answer is capped at 6000 characters before it is sent to
  the relay model.

## Migration Plan

Nothing to migrate: the new preference defaults to on, and the feature stays inactive until the proxy answers
`notebook_list` for the app's key. To roll back, turn the option off or set `NOTEBOOK_LIST_TOOL=` (empty).

