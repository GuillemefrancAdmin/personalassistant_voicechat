# Tasks

## 1. LiteLLM Mem0 hook

- [x] 1.1 Back up `D:\Github\memory\mem0\litellm\mem0_guard_callback.py` and add the header hook: memories saved in `data["metadata"]["mem0_memories"]` by the pre-call hook, returned as `x-mem0-count` and `x-mem0-memories` (base64 UTF-8 JSON, each memory capped at 500 chars). Verify: `python -m py_compile` passes.
- [x] 1.2 Tag the memories and add the citation instruction when the request has `X-Mem0-Cite: 1`; strip tags from the assistant text before `memory.add`. Verify with a unit script that imports the module, fakes a pre-call with and without the header, and checks the system block.
- [x] 1.3 Restart `litellm-proxy` and verify live with the app's key: a streamed request on `reasoning-local` returns both headers when memories match, a request without memories returns none, and with `X-Mem0-Cite: 1` the answer contains a tag.
- [x] 1.4 Document the header contract and the cite header in `deploy/litellm/README.md`.

## 2. Core

- [x] 2.1 Add `MemoryTags` (cited tags of a text, strip tags) and `UsedMemory` with header decoding; Core.Tests for `[M1]`, `[M1, M2]`, `[M1][M2]`, stripping with the space before, malformed base64/JSON giving no memories.
- [x] 2.2 `LiteLlmClient.OpenStreamAsync` takes optional request headers; `ChatStream.Memories` from the response headers. Test with a fake `HttpMessageHandler`: header sent, memories decoded.
- [x] 2.3 `AnswerRequest.CiteMemory`; the pipeline sends `X-Mem0-Cite: 1` on answer text streams (opener and continuations) when on, never on transcription or one-liners, and emits `MemoriesUsed` when a stream opens with memories. Pipeline tests with the fake handler: event emitted, header present or absent as expected.
- [x] 2.4 `SavedEntry.Memories` (tag, text), saved and loaded; an old file without it loads an empty list. Test round-trip and old-file load.
- [x] 2.5 `UserPreferences.CiteMemory` (default true), saved and restored; ConfigurationTests updated.

## 3. App

- [x] 3.1 `MainViewModel`: `CiteMemory` option (remembered), passed in requests; memories merged by tag per answer, saved with the entry, conversation turns built from the answer with tags stripped; `memories` and `completed` events and `QuestionResult.Memories` with cited flags.
- [x] 3.2 `ExchangeViewModel.Memories` (tag, text, cited from the answer), also from saved entries; « Mémoire » block in the history entry template, cited lines marked « · cité », others dimmed; « Citer la mémoire » checkbox in Réglages. Verify by screenshot in the live app.

## 4. Local control

- [x] 4.1 `cite_memory` in `ControlOptions`, `ControlState`, `ControlTools.OptionNames` and descriptions (set_options, get_state, get_events, ask results); adapter applies it on the window's path; `ControlCoverage` maps `CiteMemory` to `Option("cite_memory")`. Verify: `ControlCoverageTests` pass.
- [x] 4.2 Core.Tests against `FakeController`: `cite_memory` set and reported, unknown value rejected, memories in a waited result.
- [x] 4.3 Live check through the control MCP: set `cite_memory`, ask a question that matches a memory with relay on and wait; the result lists the memories with cited flags, a `memories` event precedes `completed`, the history entry shows the block (screenshot), and the option survives a restart.

## 5. Docs and specs

- [x] 5.1 README: the « Mémoire » block, the option and the control rows; `dotnet test` all green and `openspec validate --all --strict` passes.

## Workflow follow-up

- Archive the change (sync `memory-sources` and `local-control` into the main specs), commit on `main` and push.
