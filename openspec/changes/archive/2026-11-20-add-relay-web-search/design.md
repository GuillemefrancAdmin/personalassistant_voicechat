# Design

## Context

- In relay mode, `server.py` (`stream_answer`) streams Gemma E4B's short opening, then calls `continuation()`: one streaming chat request to `CONTINUE_MODEL` (`reasoning-local` = `gemma-4-26b-a4b-it` in LM Studio, through LiteLLM) with `reasoning_effort: "none"`, whose tokens are forwarded as SSE after `[FIN]` and markdown are stripped. That second request only starts once the opener has finished streaming, and the opener is then being spoken, so a little extra time there is mostly hidden.
- LiteLLM (1.110, `deploy/litellm`) has `search_tools:` in its config and a `POST /v1/search/{search_tool_name}` endpoint (Perplexity-style body `{query, max_results}`, response `{results: [{title, url, snippet, date}]}`). The `searxng` provider is built in and needs only `api_base`.
- LiteLLM also has a `websearch_interception` callback that runs the search loop itself, but it forces `stream=False` on intercepted requests (checked in the LiteLLM source, `integrations/websearch_interception/handler.py`).
- Docker Desktop on Windows; LiteLLM runs in the `litellm_default` network and reaches host services through `host.docker.internal`.

## Goals / Non-Goals

**Goals:**
- Keep the relay's streaming: the first word of the continuation must not wait for the whole answer.
- Zero added latency when the model doesn't search.
- Search provider configured in one place (LiteLLM), self-hosted by default, no API key.
- Off by default for existing installs until `WEB_SEARCH_TOOL` is set.

**Non-Goals:**
- Fetching and reading full web pages (snippets only in this change).
- Web search for Gemma E4B (plain answer mode) or transcribe mode.
- Tools other than web search, or a general agent loop.
- Porting to the .NET app (`port-to-dotnet-wpf`); the spec is reusable there.

## Decisions

### 1. The app runs the tool loop; LiteLLM only runs the search
`continuation()` sends the request with a `web_search` function tool, reads the stream, and if the model emits `tool_calls`, calls LiteLLM `/v1/search/{WEB_SEARCH_TOOL}`, appends the assistant tool-call message and a `tool` message with the results, and sends the next streaming request.
- *Alternative: LiteLLM `websearch_interception`.* Rejected: it converts the request to non-streaming, so a long spoken answer would be silent until fully generated (several seconds to tens of seconds), which breaks the relay's purpose. It is also tuned for Anthropic/Bedrock-style tools.
- *Alternative: the app calls SearXNG directly.* Rejected: the user wants the provider declared once in LiteLLM, swappable (Tavily, Brave, …) and usable by other clients, with keys kept out of the app.

### 2. Stream first, branch on what arrives
With tools offered, the request is still `stream: true`. Content deltas are forwarded to the user immediately (same cleaning as today). `delta.tool_calls` fragments are accumulated by index (id, name, argument JSON pieces) until the stream ends with `finish_reason: "tool_calls"`. If the model writes text and then calls the tool, the text already sent stays and the post-search answer continues after it. This gives zero added latency for timeless questions.
- *Alternative: a non-streaming "decide" call first.* Rejected: adds a full model round-trip to every relay answer.

### 3. Loop limits and the final call
At most `WEB_SEARCH_MAX_CALLS` searches (default 2). Several `tool_calls` in one response count one each. When the limit is reached, the next request is sent **without** `tools`, so the model must answer. Each search has an 8 s timeout. The overall `max_tokens` (3000) applies per request.

### 4. Tool definition and prompt
Function `web_search(query: string)`. The description and an added `WEB_SEARCH_PROMPT` (appended to the continuation system prompt only when search is offered) say: today's date (local, written in French, e.g. "mercredi 18 novembre 2026"); search only when the answer depends on recent or changing information (news, prices, weather, schedules, results, "aujourd'hui", "dernier"); write a short query in the question's language; never read URLs aloud, name a source only briefly if useful. `reasoning_effort: "none"` is kept, as without it the 26B thinks for 4–9 s.

### 5. Results given to the model
The `tool` message content is compact plain text: up to `WEB_SEARCH_MAX_RESULTS` (default 5) lines of `title — snippet (date) [domain]`, capped at about 3,000 characters, so the prompt stays small for LM Studio's context and prompt processing stays fast. On failure or no results, the content is a short French sentence saying the search is unavailable or found nothing, and to answer from what it knows and say so.

### 6. Failure handling
- Search error/timeout/no results → as above, the answer continues.
- The continuation request with `tools` rejected (4xx/5xx before any token) → retry once without `tools`, record `web_search_error`.
- Malformed tool-call arguments → treat the raw argument string (or the question) as the query.

### 7. SearXNG as the default provider
New `deploy/searxng/` stack: image `searxng/searxng` (pulled on every deploy, per the deploy rule), `settings.yml` with `search.formats: [html, json]` (the JSON API LiteLLM uses), `server.limiter: false` (single local client), `default_lang: "fr"`, secret key from `.env`. It joins LiteLLM's `litellm_default` network as an external network, so LiteLLM reaches it as `http://searxng:8080` with nothing published publicly; port `127.0.0.1:8095` is published for manual checks. LiteLLM config:
```yaml
search_tools:
  - search_tool_name: web-search
    litellm_params:
      search_provider: searxng
      api_base: http://searxng:8080
```
- *Alternative: LiteLLM's `duckduckgo` provider.* Kept as a documented zero-container fallback (fragile scraping and rate limits).
- *Alternatives: Tavily, Brave.* Documented as drop-in swaps in `config.yaml` (API key in `deploy/litellm/.env`).

### 8. Wire format to the UI
New SSE event `event: search` with `data: <query>` (one line), sent before the search runs. The UI shows "Recherche : <query>" on the message (not in the spoken text). Stats add `web_search`, `search_queries`, `search_ms`, `search_results`, `web_search_error`. The `/transcribe` form gains `web_search` (bool, default true when relay is on).

### 9. Configuration
`WEB_SEARCH_TOOL` (default empty = off), `WEB_SEARCH_MAX_RESULTS` (5), `WEB_SEARCH_MAX_CALLS` (2), `WEB_SEARCH_PROMPT` (overridable like the other prompts). `.env.example` shows `WEB_SEARCH_TOOL=web-search`.

### 10. Search decided first, announced by the opener (revision, 2026-11-18)
At the user's request the flow becomes: transcription → **decision by the 26B** → (search, in parallel with) **an opener that announces the search** → continuation with the results already in hand.
- **Decision request**: a streaming request to `CONTINUE_MODEL` with the question (plus `WEB_SEARCH_HINT`), the `web_search` tool, `WEB_SEARCH_PROMPT` and the date, *without* the opener (the opener is what pushed the model to announce instead of calling). It is read until the first content token (→ no search; the connection is closed so LM Studio stops generating) or `finish_reason: "tool_calls"` (→ search). Cost: the decision time is added before the opener's first word (~0.6–0.8 s measured for a tool call; ~0.2–0.3 s to the first text token otherwise).
- **Searches** (at most `WEB_SEARCH_MAX_CALLS`) start as `asyncio` tasks as soon as the decision is known, so they run while Gemma writes the opener and the UI starts reading it.
- **Opener**: `OPENER_SEARCH_PROMPT` (overridable) replaces `OPENER_PROMPT` when searching: react to the question, then say it is checking the latest information, no fact or number.
- **Continuation after a search**: the messages carry the decision's assistant `tool_calls` and the `tool` results, and **no tool** is offered (one search round, answered from its results; avoids a second decision delay). Without a search, the continuation keeps the tool as a safety net for a missed search.
- *Alternative: Gemma E4B decides (~0.15 s).* Rejected by the user in favour of accuracy (the 26B decided correctly 12/12).
- *Alternative: decide in parallel with a generic opener.* Rejected: the opener could not announce the search.

### 11. Gemma decides, the user confirms by voice (revision 2, 2026-11-18)

Decision 10 made the 26B decide before Gemma's opener. It searched when it should, but each switch between Gemma and the 26B on GPU 0 costs about 1 s, and lowering Gemma's context to free about 1 GB did not help (task 8.1). The user also wants to be asked before any search, since the assistant has no current information of its own. So:

- Gemma decides, with a dedicated short request (`SEARCH_DECIDE_PROMPT`, temperature 0, replies `NON` or a dated query). Gemma is already loaded for the transcription: no model switch. Asking Gemma to write a marker in its opener instead was unreliable (18/32: it often asked the question but forgot the marker); the separate request was right 48/48 times on 16 questions, in 151 ms on average.
- When it decides to search, the opener (`OPENER_SEARCH_PROMPT`) asks the user, the answer stops, and an `event: confirm` carries a single-use token and the query. The server keeps `{question, query}` in memory for 5 minutes (the app runs as one process).
- The UI sends the token with the next recording (`confirm_search`). A regex recognises common short replies; Gemma classifies the rest (`SEARCH_REPLY_PROMPT`, 36/38 alone, the misses were « D'accord », which the regex covers). Yes: `SEARCH_ACCEPTED_TEXT` is sent at once, the search starts, and the 26B answers the original question with the results passed as an earlier tool call (the decision 10 layout). No: `SEARCH_DECLINED_TEXT` and stop. Anything else: a new question.
- No tool is offered to the 26B outside a confirmed search, so it never searches without the user's agreement. The in-loop tool path of `relay_continuation` stays (tested), but the answer flow no longer uses it.

## Risks / Trade-offs

- [LM Studio may not return OpenAI `tool_calls` for Gemma 4 26B when streaming, or LiteLLM may drop `tools` for this unknown model under `drop_params`] → First task is a spike against the real stack; if `tools` is dropped, add `supports_function_calling: true` to the model's `model_info`; if streaming tool calls don't work, fall back to a non-streaming first request only when tools are offered (documented latency cost).
- [The model searches too often (adds 1.5–3 s) or never] → Prompt wording with examples; stats show how often it searches; the UI option turns it off.
- [Snippets too thin for some answers] → Accept for now; page fetching is a later change.
- [SearXNG engines get rate-limited or blocked] → SearXNG spreads queries over several engines; failure falls back to an answer; provider is swappable in LiteLLM.
- [Prompt injection from web snippets] → Results are passed as data in a `tool` message, the model only produces spoken text, and no other tool exists, so injected instructions can't trigger actions.
- [Extra second request makes the continuation start later after a search] → It is heard after the opener, and the search event lets the UI show it is searching.
- [The up-front decision delays the opener's first word for every relay question with search offered] → Measured in task 7.5; the UI option turns search off when the fastest first word matters.

## Spike Results (task 1)

Measured on 2026-11-18 against the real stack (LiteLLM 1.110 → LM Studio `gemma-4-26b-a4b-it`, `reasoning_effort: "none"`, `stream: true`):

- Tool calling works as designed, with **no LiteLLM config change** (`tools` is passed through despite `drop_params`) and no fallback needed.
- "Quelle est la météo à Montréal aujourd'hui ?": the first delta carries `role`, the call id and the name; the arguments come in about 20 small fragments (`{`, `"query`, `":`, …); the last chunk has `finish_reason: "tool_calls"`. Query written: `météo Montréal 18 novembre 2026`. First fragment at 628 ms, call complete at 820 ms.
- "Comment volent les avions ?": plain content, no tool call, first token at 162 ms (no added latency).
- Follow-up with the assistant `tool_calls` message and a `tool` message: the answer streams (first token 277 ms) and uses the result.

LiteLLM `/v1/search/web-search` (SearXNG) for "météo Montréal": 47 results in 1.9 s. Two findings shape the results formatting (decision 5): the searxng provider **ignores `max_results`** (5 asked, 47 returned), so the app keeps only the first `WEB_SEARCH_MAX_RESULTS` usable results itself; and some results carry broken redirect URLs with no host (`http:///go/v1/…`), so results without a host are skipped and duplicates (same title) dropped.

The recorded streams are kept as test fixtures (`tests_py/fixtures/recorded_streams.json`).

## Integration Results (task 6)

Measured on 2026-11-18 through the app (`/transcribe`, relay on, recorded questions):

- "Quelle est la météo à Montréal aujourd'hui ?": searched `météo Montréal 18 novembre 2026` in **7 of 8 runs**, then answered with the current forecast from the results. Warm: search 0.7–0.9 s, continuation first word 2.2–2.6 s (one outlier 3.6 s); the first, cold search took 3.0 s (first word 6.2 s). So a search costs about 1.3–1.6 s more than an answer without search, as estimated, once SearXNG is warm.
- In **1 of 8 runs the model did not search** and stated weather from memory (invented). The prompt wording is the lever (design risk "searches too often or never"); left as a follow-up to tune with more samples rather than over-fitting on one miss.
- A timeless question: no search in every run; continuation first word 909–986 ms with search offered vs 975–1008 ms without, so no added latency.
- SearXNG stopped: the search fails after 5 s (LiteLLM's connection timeout, under the app's 8 s), the model says it could not check online, and the stats report `web_search_error` (`HTTP 500 … SearxngException - Connection timeout`).

## Follow-up Fix: Announcing Instead of Calling (2026-11-18)

In real use the 26B wrote "Un instant, je vais vérifier…" and never called the tool. With the original layout (opener as an assistant turn, then a user "Continue ta réponse…"), it called `web_search` only **4 of 12** times on current-info questions (Saguenay weather, Montréal weather, last night's Canadiens game). Measured fixes, 4 runs per question:

| Layout | Weather ×2 | Canadiens (hier soir) | Timeless (must not search) |
| --- | --- | --- | --- |
| Original | 4/8 | 0/4 | 0/4 |
| Opener moved into the system prompt + "call it before writing, never announce" rule | 8/8 | 0/4 | 0/8 |
| **Same + a one-line French reminder appended to the question** (`WEB_SEARCH_HINT`) | **8/8** | **4/4** | **0/8** |

The last layout is used whenever search is offered; without search the original layout is unchanged. Through the app afterwards: 6/6 searches on those questions, 0/2 on "Pourquoi le ciel est bleu", and answers continue naturally after the opener.

Remaining limit: for last night's game, two runs gave opposite winners. Snippets alone are often ambiguous for scores (previews, older games), so the model guesses. Fetching the top page's text, or a provider that returns page content (Tavily), is the next step if that matters.

## Revision Results: Decide First (task 7.5, 2026-11-18)

Behaviour through the app: searched up front 4/4 on Saguenay ×2, Montréal and Canadiens; 0/2 on "Pourquoi le ciel est bleu"; the opener announces the search only when there is one (« Ah, la météo à Saguenay, c'est une question fréquente ! Je consulte actuellement les informations les plus récentes pour vous. »); answers use the results (« maximum prévu de 9 degrés… 5,8 degrés à Bagotville »).

Latency (client-side, request sent → first word): **~2.8 s with search off, ~5.0 s with search on**, searched or not. Breakdown with audio: decision 1.38–1.40 s and opener first token 1.05–1.08 s, versus decision 0.17–0.55 s and opener 0.06–0.12 s when measured alone.

Cause, measured: **switching between Gemma and the 26B costs about 1 s each way** (Gemma audio → decision 0.4–1.5 s, then the same decision again 0.13–0.16 s; 26B → Gemma text 1.1–1.4 s, then again 0.1–0.4 s). GPU 0 has 334 MB free and holds Gemma plus part of the 26B, so Windows moves memory between VRAM and system RAM at each switch. The decide-first flow adds two switches (Gemma → 26B → Gemma). The same cost already slows the 26B's first word in the flow without search (~1 s instead of ~0.2–0.5 s). Fix: free VRAM on GPU 0 (26B context in LM Studio, or `GEMMA_CONTEXT`), see `docs/docker-containers.md` "VRAM budget"; left to the user's choice because it affects other LiteLLM clients.

## Revision 2 Results: Gemma Decides, Voice Confirmation (task 8.6, 2026-11-18)

Through the app, with the spoken questions and synthesized replies, measured from the request to the first answer word (over 127.0.0.1: the earlier measurements in this file went to `localhost`, which on Windows first tries IPv6 and adds about 2 s to every request, so compare differences, not absolute values):

| Turn | First word | Notes |
|---|---|---|
| Question needing a search (Saguenay, Montréal, Canadien) | 0.8–1.2 s | transcription 0.45–0.75 s + decision 0.22–0.24 s; « Je n'ai pas les informations météo actuelles. Désirez-vous que je consulte le web pour vous ? » |
| Question needing no search (ciel bleu) | 0.39 s | decision 0.09 s, then the usual opener and answer |
| « Oui, vas-y. » | 0.22 s | « D'accord, je lance la recherche. » then the answer from the results (search 0.6–2.0 s, hidden behind that sentence) |
| « Non merci. » | 0.24 s | « D'accord. » and stop |
| « Pourquoi le ciel est bleu ? » as the reply | — | classified `autre`, answered as a new question |

Task 8.1 (Gemma context 65536 → 16384, about 940 MB freed on GPU 0) gave only about 0.3 s with decision 10, so the context was set back to 65536.

## Migration Plan

1. Deploy SearXNG (`deploy/searxng`, `.env` with a secret key) and add `search_tools` to `deploy/litellm/config.yaml`; restart LiteLLM; check `POST /v1/search/web-search`.
2. Ship the server and UI changes; existing installs see no change while `WEB_SEARCH_TOOL` is empty.
3. Set `WEB_SEARCH_TOOL=web-search` in the app's `.env`.
Rollback: empty `WEB_SEARCH_TOOL` (or uncheck "Recherche web"); SearXNG and the LiteLLM entry can stay.

## Open Questions

- SearXNG `default_lang`: `fr` or `fr-CA`, and which engines to enable, can be tuned after first use without changing the app.
