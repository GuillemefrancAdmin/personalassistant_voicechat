# Design

## Context

- **The hook today.** `mem0_guard_callback.py` (LiteLLM 1.110 proxy) has a pre-call hook that searches Mem0 for the
  key's user and prepends one system message: a header line, then `- fact` lines (top 5, threshold 0.3). After a
  successful call, a logging hook stores new facts from the user and assistant turn. Nothing reaches the client.
- **Which groups get memories.** The hook skips `gemma-audio`, `gemma-stt`, `voicestudio-tts`, `router-judge` and
  `embed-model`, plus any request with audio. In the app, the opener, the transcription and the search one-liners
  all use `gemma-audio`, so only the relay continuation (`CONTINUE_MODEL`, default `reasoning-local`) gets memories.
- **The app's key** is opted in (`metadata.mem0: true`).
- **LiteLLM 1.110** offers `async_post_call_response_headers_hook(data, user_api_key_dict, response,
  request_headers)`. It is called for non-streamed responses and before a stream starts. It receives the same
  `data` dict the pre-call hook changed.
- **Speech already drops tags.** `SoundTags.NormalizeForSynthesis` drops any bracketed text that isn't a known sound
  tag, so `[M1]` is already never spoken. The display only strips known sound tags.

## Goals / Non-Goals

**Goals:**
- An exact list of the memories each answer request received, available to any client.
- Best-effort tags showing which sentences rely on which memory, for clients that ask for them.
- No change for the proxy's other clients unless they opt in.

**Non-Goals:**
- Changing which model groups get memories. The spoken opener stays memory-free.
- Showing memories on the live answer card while it streams. They appear on the finished history entry, and
  agents get them as an event during the stream.
- Editing or deleting memories from the app.

## Decisions

1. **Response headers, not the response body.**
   - Headers work for streamed and non-streamed responses without touching the OpenAI-shaped body, which other
     clients parse strictly.
   - The memory text has accents, and headers are ASCII. `x-mem0-memories` is therefore base64 of UTF-8 JSON
     (`[{"tag":"M1","memory":"…"}]`). `x-mem0-count` stays readable in logs.
   - *Alternatives:*
     - An extra field in the body or the first SSE chunk would break strict parsers.
     - A side endpoint keyed by call id would need a second request and retention.

2. **Carry the memories in `data["metadata"]`.**
   - The pre-call hook saves the list under `metadata["mem0_memories"]`. The header hook reads it from the same
     `data`.
   - LiteLLM does not forward `metadata` to the provider.
   - *Alternative:* an in-memory dict keyed by `litellm_call_id`. It would need cleanup when the header hook never
     runs (failures).

3. **Citations only on request: `X-Mem0-Cite: 1`.**
   - The hook reads it from `data["proxy_server_request"]["headers"]` (lower-cased keys).
   - It is a client-side flag, but it only changes formatting. Identity and the opt-in still come only from the
     server-side key record.
   - Tagged block:

     ```text
     <header>
     [M1] fact
     [M2] fact
     When a sentence of your answer relies on one of these memories, end that sentence with its tag, for example
     [M1]. Never add a tag otherwise and never mention the tags.
     ```

   - English, like the existing header line. Gemma follows it in French answers.

4. **Remove tags before Mem0 extraction.**
   - The logging hook strips `[M1]`-style tags from the assistant text.
   - Otherwise Mem0 could store facts like "user's school date [M2]".

5. **Tag grammar.** Tags are `[Mn]`, or several in one bracket (`[M1, M2]`) because models sometimes merge them.
   - A memory is cited when its tag appears in any such bracket.
   - A shared Core helper (`MemoryTags`) parses the cited tags and strips them (with the space before them) for
     conversation turns.

6. **App requests.**
   - With « Citer la mémoire » on, every answer-mode text stream sends `X-Mem0-Cite: 1`: the opener and the
     continuation, with or without search.
   - Transcriptions and the search one-liners never send it.
   - `ChatStream` exposes the decoded memories from the response headers. A malformed header is ignored: no
     memories, no error.

7. **One list per answer.**
   - The opener and the continuation search Mem0 with the same question, so they get the same memories in the
     same order and the same tags.
   - The pipeline emits `MemoriesUsed` once per stream that has memories, as soon as it opens. The view model
     merges the lists by tag, keeping the latest text for a tag.

8. **Display.**
   - `ExchangeViewModel.Memories` is a list of tag, text and cited, with cited worked out from the answer text.
   - The history entry shows a « Mémoire » block like the search lines, with « · cité » on cited lines. Uncited
     lines are dimmed.
   - The answer text is shown with its tags.
   - `SavedEntry.Memories` is a list of tag and text. Cited is recomputed when the conversation is loaded.

9. **Control.**
   - `cite_memory` is an option (`ControlOptions.CiteMemory`, `ControlState.CiteMemory`).
   - The `memories` event carries `{id, memories: [{tag, text}]}`.
   - `QuestionResult.Memories` and the `completed` event carry `[{tag, text, cited}]`.
   - The preference `CiteMemory` maps to `Option("cite_memory")` in `ControlCoverage`.

## Risks / Trade-offs

- **The model forgets a tag, or adds a wrong one** (more likely on the small model). → The header list is exact
  whatever the tags say. The UI labels tags « cité » rather than claiming the rest of the answer is memory-free.
- **The tags read worse on screen.** → The option turns them off. The list still shows.
- **Large headers.** 5 memories is about 1–2 KB of base64, well under proxy and HttpClient limits. → The hook caps
  each memory at 500 characters in the header.
- **A LiteLLM upgrade renames or drops the header hook.** → The answer still works, just without the headers. The
  hook logs a warning.
- **The hook file isn't version-controlled.** → Back it up as `mem0_guard_callback.py.bak-<date>` before editing,
  and document the header contract in this repo's `deploy/litellm/README.md`.

## Migration Plan

1. Back up and edit the hook, then restart `litellm-proxy`. Check with `curl -i`: the headers appear on a streamed
   request, and tags appear with `X-Mem0-Cite: 1`.
2. Ship the app. Saved conversations without `memories` load with an empty list.
3. *Rollback:* restore the backup and restart. The app shows no memory block when the headers are missing.
