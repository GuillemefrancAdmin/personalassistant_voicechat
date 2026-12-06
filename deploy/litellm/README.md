# LiteLLM stack: moved

The LiteLLM proxy stack (proxy :4000 + Postgres + Qdrant for Mem0 memory) now lives in
`D:\Github\memory\mem0\litellm` (moved 2026-11-19). Compose project, container, network
(`litellm_default`) and volume names are unchanged, so SearXNG and the apps keep working.

```powershell
cd D:\Github\memory\mem0\litellm; docker compose up -d
.\deploy\start-all.ps1 -WithLiteLLM   # still works: -LiteLLMDir defaults to that folder
```

## Voice Studio fields (`voicestudio_params_callback.py`)

The `voicestudio-tts` route goes through LiteLLM's OpenAI speech adapter, which keeps only `response_format`, `speed`
and `instructions`: the app's `language` (`fr`), `seed` and `num_step` were dropped, so OmniVoice guessed the
language of each sentence (French read with the accent of an English reference clip, 2026-11-28).
`voicestudio_params_callback.py` in that folder (registered in `litellm_settings.callbacks`, mounted read-only like
`mem0_guard_callback.py`) moves Voice Studio's extension fields (`language`, `seed`, `num_step`, `stream_format`,
`instruct`, `guidance_scale`, `duration`…) into the request's `extra_body`, so they reach Voice Studio. It wraps a
LiteLLM 1.110 internal (`OpenAIChatCompletion.async_audio_speech`): after a LiteLLM upgrade, check that the proxy log
still says `voicestudio_params: forwarding Voice Studio fields` and that `test_stack.py --only audio` passes its
« receives language and seed » check. If the internal moved, the callback stays out of the way and speech works
without those fields.

## Voice list (`GET /v1/audio/voices`)

LiteLLM has no route for Voice Studio's voice list, so the same callback adds a read-only `GET /v1/audio/voices`
(and `/audio/voices`) to the proxy (2026-11-29). It checks the LiteLLM key like any route, then forwards to Voice Studio
(`VOICESTUDIO_API_BASE`, default `http://host.docker.internal:3900`) with `VOICESTUDIO_API_KEY`. The app then talks
only to LiteLLM: `VOICE_STUDIO_VOICES_URL` and `WHISPER_URL` stay empty. A virtual key needs the route in its
`allowed_routes` (the app's key: `["llm_api_routes", "/v1/audio/voices", "/audio/voices"]`, set with `/key/update`);
otherwise the proxy answers 403. `pass_through_endpoints` with `auth: true` was not used: giving a key access to a
pass-through route needs LiteLLM Enterprise. Check after a LiteLLM upgrade: the proxy log says
`voicestudio_params: voice list at GET /v1/audio/voices`.

## Mem0 memory sources (headers)

**Context, profile and duplicates** (`mem0_guard_callback.py`, 2026-11-29):

- `X-Mem0-Context` (base64 of UTF-8, at most 300 characters): what the assistant had just said. The stored turn becomes `(Context, what the assistant had just said: "…") <user text>`, and the extraction rules say the context only explains the reply and is never a fact. A new note that only repeats the context is deleted.
- `X-Mem0-Profile: 1`: the user's stored facts (`get_all`), newest first, no question logs, at most `MEM0_PROFILE_MAX` (30) and 2,500 characters, given after the identity facts and before the question's own hits. The response header lists at most about 9,000 characters of memories.
- **Duplicates:** Mem0 re-reads the user's last 10 messages (`/app/.mem0/history.db`, table `messages`) at each write and re-extracts facts from them, worded again. A new note equal to an existing one (without case, punctuation or a leading « The user ») is deleted right after it is stored (`dropped_duplicates` in the log), and the profile skips copies.
- **Deleting test facts:** delete the Qdrant points **and** the test messages in `history.db` (`messages`, `session_scope = 'user_id=…'`). Otherwise Mem0 extracts them again at the next write. `test_stack.py` does both for its throw-away users (scenario `memory_context`).
- **Only the relay model gets memories:** `gemma-audio` stays in `MEM0_EXCLUDED_MODELS` for speed. The app's relances are therefore written by `CONTINUE_MODEL`, and for a question about the user the Gemma opener only leads in.

**Memory per person speaking** (2026-12-06):

- `X-Mem0-Speaker: <voice profile id>` (1–64 letters, digits, `-`, `_`; anything else is ignored): the app sends the
  speaker recognised in the question, else who asked the pending search or notebook question, else the active profile,
  with answers, relances and onboarding answers; nothing for the guest. The proxy then searches and stores in that
  person's store `<account>::<speaker>` inside the key's account (it can never reach another account).
- Unrecognised people share one store, `<account>::guest`: with recognition on and a voice enrolled, the app sends
  `X-Mem0-Speaker: guest` for a voice analysed that matched nobody and while the active profile is « Invité ». A voice
  too short to judge, or a failed identification, keeps the active profile; with recognition off, nothing is sent.
- `MEM0_OWNER_SPEAKERS="<account user_id>=<owner's voice profile id>[,…]"`: the account owner's voice keeps the
  account's own memory, which the owner's other tools (OpenBot, Open WebUI) share. Requests without the header use it too.
- Another person also gets the owner's notes that match the question, after their own, under « Notes about another
  person, the account owner… »; in `x-mem0-memories` they start with « (account owner) ».
- Health and diet facts (`MEM0_STANDING_PATTERN`: allergies, intolerances, conditions, medication, diets; at most 5) of
  the store in use come with every request: an indirect question (« Je peux manger un sandwich au beurre d'arachide ? »)
  scores under the threshold against « User has a peanut allergy ».
- Checks: `test_stack.py --only memory_speaker`; `test_mem0_french.py` and `bench_mem0_extraction.py` measure storing and
  retrieving French facts.

**Memory maintenance** (scheduled tasks, 2026-12-06): `X-Mem0-Maintain: list | add | delete` on a chat completion makes the
proxy answer itself, without calling a model (LiteLLM `mock_response`), for the store chosen like any memory request (the
key's account narrowed by `X-Mem0-Speaker`). The user message holds the JSON argument and the assistant message is the
JSON result; nothing is extracted or stored from the request:

| `X-Mem0-Maintain` | User message | Answer |
| --- | --- | --- |
| `list` | `{}` | `{"notes": [{"id", "text", "date", "time"}, …]}` oldest first, at most 500 |
| `add` | `{"text": "…"}` | `{"added": true, "id"}`; the text is stored exactly as given (no extraction); `{"added": false, "reason": "duplicate"}` when a note says the same (case, punctuation and a leading « The user » ignored) |
| `delete` | `{"id": "…"}` | `{"deleted": true}`; `{"deleted": false, "reason": "not_in_this_store"}` for an id of another person's store |

A failure is `{"error": "…"}`. After editing `mem0_guard_callback.py`, `docker restart litellm-proxy` (a bind-mounted file is read at
start; `docker compose up -d` does not restart an unchanged container). Check: `test_stack.py --only memory_maintain`.

`mem0_guard_callback.py` in that folder reports the long-term memories it gave the model, so the app can show them
under each answer (« Mémoire »):

| Direction | Header | Meaning |
| --- | --- | --- |
| response | `x-mem0-count` | Number of memories given to the model (absent when none) |
| response | `x-mem0-memories` | Base64 of UTF-8 JSON `[{"tag": "M1", "memory": "…"}, …]`, in the order given to the model (each memory at most 500 characters) |
| request | `X-Mem0-Query` | The user's question, base64 of UTF-8: memories are searched with it and it is stored as the user's turn, instead of the last user message (the app's relay continuation ends with an instruction to continue). Missing or undecodable: the last user message, as before |
| request | `X-Mem0-Cite: 1` | Give the memories tagged `[M1]`, `[M2]`… and ask the model to end each sentence that relies on one with its tag. Without it, memories are given untagged as before. Tags are stripped before new facts are extracted. |
| request | `X-Mem0-Maintain` | `list`, `add` or `delete` a note of the speaker's store, answered by the proxy (see above) |
| request | `X-Mem0-Speaker` | The person speaking (voice profile id): memories are read and stored in that person's own store (see above). Missing: the account's memory, as before |

Both work for streamed and non-streamed chat completions (LiteLLM's `async_post_call_response_headers_hook`). Only
keys with `metadata: {"mem0": true}` get memories; groups listed in `MEM0_EXCLUDED_MODELS` (by default
`gemma-audio`, `voicestudio-tts`, `router-judge`, `embed-model`) never do, so in this app only the relay
continuation (`CONTINUE_MODEL`) receives them. The master key is recognised by its alias and LiteLLM's admin user id,
not by the caller's role: a personal key owned by an admin user gets its memories.

Check: `curl -i -H "Authorization: Bearer <key>" -H "X-Mem0-Cite: 1" http://127.0.0.1:4000/v1/chat/completions -d '{"model":"reasoning-local","messages":[{"role":"user","content":"…"}]}'`.

### Memory relevance and age

The hook gives the model only memories scoring at least `MEM0_THRESHOLD` (default `0.66`; this stack's
`docker-compose.yml` sets `0.28`) and no more than `MEM0_RELATIVE_GAP` (default `0.08`; set to `0.06`) below the best
one, at most `MEM0_TOP_K` (5).

**Identity facts come with every answer.** Two more searches run with fixed questions, « What is the assistant's name? »
and « What is the user's name? » (`MEM0_IDENTITY_QUERIES`, separated by `|`, empty = off), and their best 2 facts each
(`MEM0_IDENTITY_TOP_K`, scoring at least `MEM0_IDENTITY_THRESHOLD`, 0.5) are given first. The user's own question cannot
find them reliably: « Quel est ton nom ? » matches every memory about a name, and « the user's name is Félix » outranked
« the assistant is called Georges » (0.42 against 0.33, 2026-11-28), so the name given to the assistant never reached it.

**What is stored.** The extraction keeps lasting facts only (`custom_instructions`, overridden by
`MEM0_CUSTOM_INSTRUCTIONS`): a name given to the assistant is written as a fact about it, and a note that only says the user
asked, greeted or counted aloud is deleted right after it is stored. Such notes used to take every recall slot.

With `nomic-embed-text` v1.5 the
scores are compressed: on this store, unrelated memories scored 0.58–0.64 and relevant ones 0.70–0.79 (probe of
2026-11-22). After changing the embedding model, probe again: in the LiteLLM container, search a few questions with
`threshold=0` through `AsyncMemory.from_config(build_mem0_config())` and look where related and unrelated hits fall.

Each memory is given with the date it was stored (`[M1] (2026-11-20) …`), under a header saying these are notes
from past conversations: use one only when it directly concerns the question, never as current weather, times,
prices or availability, and ignore one that conflicts with the question or search results. New memories are
extracted from the user's message only, never from the assistant's answer. `X-Mem0-Readonly: 1` gives memories but
stores nothing (used by `tools/answer-eval` and by the app's startup checks, whose « Dis bonjour. » was stored as « the
user greeted the assistant » at every launch).

## NotebookLM notebooks

The app uses the proxy's `notebooklm` MCP server in two ways.

**Asking a notebook** (« Carnets NotebookLM »). The app calls the tools itself through LiteLLM's REST route, with the
app's key and `X-Assistant-Name`:

```
POST {proxy}/mcp-rest/tools/call        (the proxy root, not /v1)
{"server_id": "notebooklm", "name": "notebook_list" | "notebook_ask" | "notebook_get", "arguments": {...}}
```

The reply is `{"content": [{"type": "text", "text": "<tool JSON>"}], "structuredContent": <tool JSON>}`, and the app
reads `structuredContent` first. `notebook_list` takes about 0.5 s. `notebook_ask(question, notebook)` takes 25 to
35 s and gives `answer` (markdown with `[1, 2]` marks) and the cited source ids. When no single notebook matches, it
answers at once with `status: "error"` and `notebooks` (every title). `notebook_get(notebook_id)` gives the sources'
titles. The server name and tool names are `NOTEBOOK_SERVER`, `NOTEBOOK_LIST_TOOL` and `NOTEBOOK_ASK_TOOL`.

### Google sign-in from the app

The `notebooklm` server works with a Google login (cookies) that expires. Then every tool answers « Authentication
expired. Run 'nlm login'… », and the app shows « Connexion Google requise pour tes carnets ». The server reads this PC's
`~/.notebooklm-mcp-cli` (mounted as `/data`, see `docker-compose.yml`) on every call, so `nlm login` on this PC renews
its login without a restart. The app's **Se connecter à Google** (or the control tool `google_sign_in`) does exactly
that: `nlm login`, `nlm login --check`, then `notebook_list` again. Its endings: `restored`, `tool_missing` (no `nlm`:
`uv tool install notebooklm-mcp-cli`), `cancelled`, `timeout`, `invalid` (the check failed), `not_shared` (the login
here is valid but the server still says it expired: it doesn't use this PC's folder, so run `nlm login` where it runs)
and `failed`.

**Never push cookies with `save_auth_tokens`.** That server tool keeps only the "essential" cookies (SID, HSID, …), and
Google no longer accepts that set: on 2026-12-05 each push replaced the full login (30 to 57 cookies) and cut
NotebookLM off, for the proxy and for `nlm` on this PC alike. `nlm login` repaired it. The tool is left out of the
server's `allowed_tools`, and `notebooklm_tools_callback.py` refuses it anyway to keys without
`metadata.notebooklm_auth` (no key has it).

### The app key's settings

Set with `/key/update` and the master key. Keep the key's other `metadata` (`mem0`) when you change it, because
`metadata` is replaced as a whole.

| Setting | Value | For |
|---|---|---|
| `metadata.notebooklm` | `true` | `notebooklm_tools_callback.py` gives the model the NotebookLM tools in chat, so « Crée un carnet… » creates one |
| `object_permission.mcp_servers` | `["notebooklm"]` | Without it, LiteLLM refuses a chat request that carries the NotebookLM tool (403) |
| `allowed_routes` | `["llm_api_routes", "/v1/audio/voices", "/audio/voices"]` | The voice list |

`NOTEBOOKLM_TOOL_MODELS` (litellm service, `docker-compose.yml`) lists the models that get the chat tool:
`relay-gemma-26b,reasoning-fast`, the answer models. The app makes several requests per question (the one-line search
and notebook decisions and Gemma's opener use `gemma-audio`). With the tool on all of them, one « crée un carnet »
created the notebook twice. Empty means every model.

**Notebooks the model creates** while it answers. The proxy runs the model's NotebookLM tools itself, so the app
never sees a `notebook_create` call. The proxy reports each notebook it created for the answer in one of two places:

| Where | Name | Value |
| --- | --- | --- |
| response header | `X-NotebookLM-Created` | Percent-encoded UTF-8 JSON `[{"id": "…", "title": "…", "url": "…"}]` (`url` optional) |
| stream chunk | `notebooklm_created` | The same array (or the same percent-encoded string), in a chunk of the SSE stream, normally the last before `[DONE]` |

The header alone is not enough for streamed answers: LiteLLM sends response headers
(`async_post_call_response_headers_hook`) before the first token, and a notebook created during generation is only
known after that. So a notebook created mid-answer goes in the stream field. The app reads both, counts a notebook
reported twice once (by id), ignores and logs a malformed report, and shows each notebook on the answer as
« 📓 Carnet créé : <titre> ». Clicking the line opens it in Chrome. The app only ever opens
`https://notebooklm.google.com` addresses: any other `url` (the server currently writes `notebook.google.com`) is
replaced by `https://notebooklm.google.com/notebook/<id>`. Until the proxy sends this report, no « Carnet créé » line
appears and nothing else changes.
