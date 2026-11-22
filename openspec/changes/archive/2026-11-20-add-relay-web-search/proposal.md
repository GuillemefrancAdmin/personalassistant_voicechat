# Proposal

## Why

The relay model (`gemma-4-26b-a4b-it` in LM Studio) only knows what was in its training data, so it answers questions about news, prices, weather, results or anything "aujourd'hui" with stale or invented facts, and it doesn't even know today's date. Letting it search the web when it needs to makes relay answers current without slowing down the questions that don't need a search.

## What Changes

- **Web search for the relay model, decided by the model.** In relay mode, the continuation request to `CONTINUE_MODEL` offers a `web_search` function tool. When the model calls it, the app runs the search, returns the results to the model, and streams the answer that follows. When it doesn't call it, the answer streams exactly as today.
- **Search runs through LiteLLM.** The app calls LiteLLM's `/v1/search` endpoint with a configured search tool name. The search provider (and any key) is declared once in `deploy/litellm/config.yaml` (`search_tools:`), so it can be swapped without touching the app.
- **New self-hosted SearXNG service** in `deploy/searxng/` (no API key, queries stay on this machine), declared in LiteLLM as the default search tool.
- **Today's date in the relay prompt**, so the model can tell when a question needs current information.
- **New settings**: `WEB_SEARCH_TOOL` (LiteLLM search tool name; empty = web search off), `WEB_SEARCH_MAX_RESULTS`, `WEB_SEARCH_MAX_CALLS`.
- **New UI option "Recherche web"** (shown when relay is on, remembered in the browser, default on), sent as a form field like `relay`.
- **Visible searches**: a new SSE event tells the UI what was searched, so the message shows "Recherche : …"; the stats report the queries, the search time and the result count.
- Plain answer mode (Gemma E4B alone) and transcribe mode are unchanged. With `WEB_SEARCH_TOOL` empty or the option off, relay behaves exactly as today.

## Capabilities

### New Capabilities
- `answer-web-search`: how the relay model may search the web while answering: when the tool is offered, how a search is run through LiteLLM and fed back, the limits, what the user sees, and how failures fall back to a normal answer.

### Modified Capabilities
<!-- None: the repo has no main specs yet (the only specs live in the in-progress port-to-dotnet-wpf change). The relay's opening, cap and continuation stay as they are. -->

## Impact

- **Code**: `server.py` (`stream_answer` continuation: tool loop, search call, date in prompt, new SSE event and stats; `/transcribe` form field `web_search`), `personalassistant-voicechat.jsx` (option, event, stats display).
- **Deployment**: new `deploy/searxng/` (compose file, `settings.yml` with the JSON API enabled); `deploy/litellm/config.yaml` gains `search_tools:`; `deploy/start-all.ps1` starts SearXNG; docs updated (`deploy/README.md`, `docs/docker-containers.md`, `README.md`, `.env.example`).
- **Dependencies**: no new Python package (httpx already in use). Relies on LM Studio returning OpenAI-style `tool_calls` for Gemma 4 26B and on LiteLLM ≥ 1.110 `/v1/search` with the `searxng` provider; both are checked first.
- **Latency**: no change for questions the model answers without searching; one search plus a second model call (about 1.5–3 s) when it does search, heard after Gemma's spoken opener.
- **Privacy**: search queries leave the machine only through SearXNG to the engines it aggregates; no API key or account.
- **Related change**: `port-to-dotnet-wpf` plans to replace `server.py`; if it lands first, the same behavior moves to its core library (the spec is written to be implementation-neutral).
