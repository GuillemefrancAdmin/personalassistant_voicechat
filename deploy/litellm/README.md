# LiteLLM stack: moved

The LiteLLM proxy stack (proxy :4000 + Postgres + Qdrant for Mem0 memory) now lives in
`D:\Github\memory\mem0\litellm` (moved 2026-11-19). Compose project, container, network
(`litellm_default`) and volume names are unchanged, so SearXNG and the apps keep working.

```powershell
cd D:\Github\memory\mem0\litellm; docker compose up -d
.\deploy\start-all.ps1 -WithLiteLLM   # still works: -LiteLLMDir defaults to that folder
```

## Mem0 memory sources (headers)

`mem0_guard_callback.py` in that folder reports the long-term memories it gave the model, so the app can show them
under each answer (« Mémoire »):

| Direction | Header | Meaning |
| --- | --- | --- |
| response | `x-mem0-count` | Number of memories given to the model (absent when none) |
| response | `x-mem0-memories` | Base64 of UTF-8 JSON `[{"tag": "M1", "memory": "…"}, …]`, in the order given to the model (each memory at most 500 characters) |
| request | `X-Mem0-Query` | The user's question, base64 of UTF-8: memories are searched with it and it is stored as the user's turn, instead of the last user message (the app's relay continuation ends with an instruction to continue). Missing or undecodable: the last user message, as before |
| request | `X-Mem0-Cite: 1` | Give the memories tagged `[M1]`, `[M2]`… and ask the model to end each sentence that relies on one with its tag. Without it, memories are given untagged as before. Tags are stripped before new facts are extracted. |

Both work for streamed and non-streamed chat completions (LiteLLM's `async_post_call_response_headers_hook`). Only
keys with `metadata: {"mem0": true}` get memories; groups listed in `MEM0_EXCLUDED_MODELS` (by default
`gemma-audio`, `gemma-stt`, `voicestudio-tts`, `router-judge`, `embed-model`) never do, so in this app only the relay
continuation (`CONTINUE_MODEL`) receives them. The master key is recognised by its alias and LiteLLM's admin user id,
not by the caller's role: a personal key owned by an admin user gets its memories.

Check: `curl -i -H "Authorization: Bearer <key>" -H "X-Mem0-Cite: 1" http://127.0.0.1:4000/v1/chat/completions -d '{"model":"reasoning-local","messages":[{"role":"user","content":"…"}]}'`.

### Memory relevance and age

The hook gives the model only memories scoring at least `MEM0_THRESHOLD` (default `0.66`) and no more than
`MEM0_RELATIVE_GAP` (default `0.08`) below the best one, at most `MEM0_TOP_K` (5). With `nomic-embed-text` v1.5 the
scores are compressed: on this store, unrelated memories scored 0.58–0.64 and relevant ones 0.70–0.79 (probe of
2026-11-22). After changing the embedding model, probe again: in the LiteLLM container, search a few questions with
`threshold=0` through `AsyncMemory.from_config(build_mem0_config())` and look where related and unrelated hits fall.

Each memory is given with the date it was stored (`[M1] (2026-11-20) …`), under a header saying these are notes
from past conversations: use one only when it directly concerns the question, never as current weather, times,
prices or availability, and ignore one that conflicts with the question or search results. New memories are
extracted from the user's message only, never from the assistant's answer. `X-Mem0-Readonly: 1` gives memories but
stores nothing (used by `tools/answer-eval`).
