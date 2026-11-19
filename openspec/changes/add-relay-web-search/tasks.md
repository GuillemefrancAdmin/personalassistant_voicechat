# Tasks

## 1. Spike: tool calling on the real stack

- [x] 1.1 Send a streaming chat request with a `web_search` function tool to LiteLLM `reasoning-local` (`reasoning_effort: "none"`) for a current-events question and for a timeless one; verify the first stream contains `delta.tool_calls` ending with `finish_reason: "tool_calls"` and the second streams plain content. If LiteLLM drops `tools`, add `supports_function_calling: true` to `reasoning-local`'s `model_info` in `deploy/litellm/config.yaml` and re-check. Record the outcome (and any fallback from design decision "Risks") in design.md.
- [x] 1.2 Send a follow-up request with the assistant tool-call message and a `tool` result message; verify the 26B streams an answer that uses the result.

## 2. SearXNG and the LiteLLM search tool

- [x] 2.1 Add `deploy/searxng/` (`docker-compose.yml` with `searxng/searxng`, joined to the external `litellm_default` network, port `127.0.0.1:8095`; `settings.yml` with `search.formats: [html, json]`, `server.limiter: false`, `default_lang: "fr"`; `.env.example` with `SEARXNG_SECRET`); verify `docker compose up -d` is healthy and `http://127.0.0.1:8095/search?q=test&format=json` returns results.
- [x] 2.2 Add `searxng` to `deploy/start-all.ps1` (started after LiteLLM, whose network it joins; pulled like the others); verify `.\deploy\start-all.ps1 -WithLiteLLM` pulls and starts it.
- [x] 2.3 Add `search_tools` (`web-search`, provider `searxng`, `api_base: http://searxng:8080`) to `deploy/litellm/config.yaml`, with commented Tavily/Brave/DuckDuckGo alternatives; restart LiteLLM and verify `POST /v1/search/web-search` with `{"query": "météo Montréal", "max_results": 5}` returns results with title, URL and snippet.
- [x] 2.4 Document the SearXNG stack and the search tool in `deploy/README.md` and `docs/docker-containers.md` (purpose, network, check command, swapping providers); verify the documented check command works as written.

## 3. Server: search plumbing

- [x] 3.1 Add `pytest` as a dev dependency (`uv add --dev pytest`) and a `tests_py/` folder; verify `uv run pytest` runs (zero tests is fine).
- [x] 3.2 Add settings `WEB_SEARCH_TOOL` (default empty), `WEB_SEARCH_MAX_RESULTS` (5), `WEB_SEARCH_MAX_CALLS` (2) and `WEB_SEARCH_PROMPT` to `server.py`; verify with a test that empty `WEB_SEARCH_TOOL` means search is not offered.
- [x] 3.3 Implement the search call (LiteLLM `/v1/search/{WEB_SEARCH_TOOL}`, 8 s timeout, same API key) and the compact results text (title — snippet (date) [domain], about 3,000 characters max, French "search unavailable / nothing found" text on failure); verify with tests using `httpx.MockTransport` for success, error status, timeout and empty results.
- [x] 3.4 Implement the accumulation of streamed `delta.tool_calls` fragments (by index: id, name, argument pieces) and argument parsing with the raw-string fallback; verify with tests on recorded stream chunks from task 1.1, including two tool calls in one response and malformed JSON.
- [x] 3.5 Build the date sentence in French (e.g. "Nous sommes le mercredi 18 novembre 2026.") for `WEB_SEARCH_PROMPT`; verify with a test using a fixed date.

## 4. Server: tool loop in the relay continuation

- [x] 4.1 Extend `continuation()` so that, when search is offered (relay, `WEB_SEARCH_TOOL` set, `web_search` form field true), it sends the `web_search` tool and the date prompt, forwards content deltas at once, and on `finish_reason: "tool_calls"` runs the searches, appends the assistant and `tool` messages and streams the next request; verify with a mocked-LiteLLM test that a no-tool stream passes through unchanged and a tool-call stream yields the post-search answer.
- [x] 4.2 Enforce `WEB_SEARCH_MAX_CALLS` (final request sent without `tools`) and the retry without tools when the tool request is rejected; verify with tests for the third call being refused and for a 400 on the first request.
- [x] 4.3 Emit `event: search` (one-line query) before each search and add `web_search`, `search_queries`, `search_ms`, `search_results`, `web_search_error` to the stats; verify with a test reading the SSE output.
- [x] 4.4 Add the `web_search` form field to `POST /transcribe` (default true; ignored unless relay applies) and document it, the SSE event, the stats and the new settings in `README.md` and `.env.example`; verify a `curl` relay request with `web_search=false` reports `web_search` = false.

## 5. UI

- [x] 5.1 Add the "Recherche web" option under "Relais modèle avancé" in `personalassistant-voicechat.jsx` (shown only with relay, default on, remembered in `localStorage`) and send it as `web_search`; verify in the browser that it hides with relay off and survives a reload.
- [x] 5.2 Handle `event: search`: show "Recherche : <query>" on the answer message, never in the spoken text; show the search stats with the other relay stats; verify in the browser with a current-events question.

## 6. Integration check

- [x] 6.1 With the full stack running and `WEB_SEARCH_TOOL=web-search`, ask by voice in relay mode "Quelle est la météo à Montréal aujourd'hui ?" and "Comment volent les avions ?"; verify the first shows a search and a current answer, the second shows no search and its first continuation word arrives as fast as before (compare `continue_first_token_ms` with web search off).
- [x] 6.2 Stop SearXNG and repeat the current-events question; verify an answer is still spoken and the stats show `web_search_error`.

## 7. Revision: decide first, opener announces the search

- [x] 7.1 Add the up-front decision (streaming 26B request with the tool, without the opener; stops at the first text token) and verify with mocked-LiteLLM tests that a tool call yields the queries and text yields no search, and that the request is closed early.
- [x] 7.2 Add `OPENER_SEARCH_PROMPT` and use it for Gemma's opener when the decision is to search; start the searches as parallel tasks; verify with a test that the opener request uses the search prompt and that searches start before the opener finishes.
- [x] 7.3 Make `relay_continuation` accept the up-front searches (assistant `tool_calls` + `tool` results, no tool offered) and keep the tool when there was no search; emit the `search` events before the opener tokens and add `search_decision_ms` to the stats; verify with tests reading the SSE output.
- [x] 7.4 Document the new flow, `OPENER_SEARCH_PROMPT` and `search_decision_ms` in `README.md` and `.env.example`; verify the documented names match the code.
- [x] 7.5 Through the app, ask the Saguenay, Montréal, Canadien and "ciel bleu" questions; verify searches happen up front, the opener announces them (and only them), answers use the results, and record the opener's first-word delay with and without search in design.md.

## 8. Revision 2: Gemma decides, the user confirms by voice

- [x] 8.1 Measure whether freeing VRAM on GPU 0 (Gemma context 65536 → 16384) removes the model-switch delay of task 7; record the result and restore the context if it does not.
- [x] 8.2 Measure Gemma as the search decider (marker in the opener vs a separate `NON`-or-query request) and as the reply classifier on varied questions and replies; keep the approach that is right every time.
- [x] 8.3 Replace the 26B decision with Gemma's (`SEARCH_DECIDE_PROMPT`); when a search is needed, use `OPENER_SEARCH_PROMPT` to ask the user, end the answer with `event: confirm` (token, query) and keep the pending search for 5 minutes; offer no tool otherwise.
- [x] 8.4 Add `confirm_search`: recognise common replies, classify others with Gemma (`SEARCH_REPLY_PROMPT`); on yes say `SEARCH_ACCEPTED_TEXT`, run the search and answer the original question; on no say `SEARCH_DECLINED_TEXT` and stop; otherwise handle a new question. Verify each case, an expired token and a decision error with mocked-LiteLLM tests.
- [x] 8.5 UI: send the token with the next recording, show the proposed search (« réponds oui ou non ») and the new stats; document the flow, the settings, `confirm_search`, `event: confirm` and the stats in `README.md` and `.env.example`.
- [x] 8.6 Through the app, run question + « oui », question + « non », question + another question, and a timeless question; record the first-word delays in design.md.
